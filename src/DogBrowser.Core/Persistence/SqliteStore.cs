using DogBrowser.Core.Sites;
using DogBrowser.Core.Trails;
using Microsoft.Data.Sqlite;

namespace DogBrowser.Core.Persistence;

/// <summary>Per-window UI state that is not part of the shared tree.</summary>
public sealed record WindowState(int WindowId, IReadOnlySet<long> ExpandedNodeIds, long? CurrentNodeId);

/// <summary>
/// SQLite storage for the tree, per-window state and site rules. One file per
/// profile, WAL mode, every change written right away.
/// </summary>
public sealed class SqliteStore : ITrailRepository, IDisposable
{
    private const int SchemaVersion = 1;
    private readonly SqliteConnection _db;

    public SqliteStore(string path)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } dir)
            Directory.CreateDirectory(dir);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        _db.Open();
        Exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=OFF;");
        Migrate();
    }

    /// <summary>An in-memory database, for tests.</summary>
    public static SqliteStore InMemory() => new(":memory:");

    private void Migrate()
    {
        var version = Convert.ToInt32(Scalar("PRAGMA user_version"));
        if (version >= SchemaVersion)
            return;
        Exec("""
            CREATE TABLE IF NOT EXISTS nodes (
                id INTEGER PRIMARY KEY,
                parent_id INTEGER NULL,
                sort_key REAL NOT NULL,
                kind INTEGER NOT NULL,
                title TEXT NOT NULL DEFAULT '',
                url TEXT NULL,
                favicon TEXT NULL,
                emoji TEXT NULL,
                note TEXT NULL,
                created_at TEXT NOT NULL,
                last_visited_at TEXT NULL,
                closed_at TEXT NULL,
                scroll_y REAL NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS ix_nodes_parent ON nodes(parent_id, sort_key);
            CREATE TABLE IF NOT EXISTS window_state (
                window_id INTEGER NOT NULL,
                node_id INTEGER NOT NULL,
                expanded INTEGER NOT NULL DEFAULT 0,
                is_current INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (window_id, node_id)
            );
            CREATE TABLE IF NOT EXISTS site_rules (
                domain TEXT PRIMARY KEY COLLATE NOCASE,
                links_in_place INTEGER NOT NULL DEFAULT 0,
                adblock_paused INTEGER NOT NULL DEFAULT 0,
                popup_policy INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS settings (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
            """);
        Exec($"PRAGMA user_version = {SchemaVersion}");
    }

    // ---- nodes ----

    public IReadOnlyList<TrailNode> LoadAll()
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT id, parent_id, sort_key, kind, title, url, favicon, emoji, note, created_at, last_visited_at, closed_at, scroll_y FROM nodes";
        using var r = cmd.ExecuteReader();
        var list = new List<TrailNode>();
        while (r.Read())
        {
            list.Add(new TrailNode
            {
                Id = r.GetInt64(0),
                ParentId = r.IsDBNull(1) ? null : r.GetInt64(1),
                SortKey = r.GetDouble(2),
                Kind = (NodeKind)r.GetInt32(3),
                Title = r.GetString(4),
                Url = r.IsDBNull(5) ? null : r.GetString(5),
                FaviconUrl = r.IsDBNull(6) ? null : r.GetString(6),
                Emoji = r.IsDBNull(7) ? null : r.GetString(7),
                Note = r.IsDBNull(8) ? null : r.GetString(8),
                CreatedAt = DateTimeOffset.Parse(r.GetString(9)),
                LastVisitedAt = r.IsDBNull(10) ? null : DateTimeOffset.Parse(r.GetString(10)),
                ClosedAt = r.IsDBNull(11) ? null : DateTimeOffset.Parse(r.GetString(11)),
                ScrollY = r.GetDouble(12),
            });
        }
        return list;
    }

    public void Upsert(IEnumerable<TrailNode> nodes)
    {
        using var tx = _db.BeginTransaction();
        using var cmd = _db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO nodes (id, parent_id, sort_key, kind, title, url, favicon, emoji, note, created_at, last_visited_at, closed_at, scroll_y)
            VALUES ($id, $parent, $sort, $kind, $title, $url, $favicon, $emoji, $note, $created, $visited, $closed, $scroll)
            ON CONFLICT(id) DO UPDATE SET
                parent_id=excluded.parent_id, sort_key=excluded.sort_key, kind=excluded.kind, title=excluded.title,
                url=excluded.url, favicon=excluded.favicon, emoji=excluded.emoji, note=excluded.note,
                last_visited_at=excluded.last_visited_at, closed_at=excluded.closed_at, scroll_y=excluded.scroll_y
            """;
        var p = new Dictionary<string, SqliteParameter>();
        foreach (var name in new[] { "$id", "$parent", "$sort", "$kind", "$title", "$url", "$favicon", "$emoji", "$note", "$created", "$visited", "$closed", "$scroll" })
            p[name] = cmd.Parameters.Add(new SqliteParameter { ParameterName = name });
        foreach (var n in nodes)
        {
            p["$id"].Value = n.Id;
            p["$parent"].Value = (object?)n.ParentId ?? DBNull.Value;
            p["$sort"].Value = n.SortKey;
            p["$kind"].Value = (int)n.Kind;
            p["$title"].Value = n.Title;
            p["$url"].Value = (object?)n.Url ?? DBNull.Value;
            p["$favicon"].Value = (object?)n.FaviconUrl ?? DBNull.Value;
            p["$emoji"].Value = (object?)n.Emoji ?? DBNull.Value;
            p["$note"].Value = (object?)n.Note ?? DBNull.Value;
            p["$created"].Value = n.CreatedAt.ToString("O");
            p["$visited"].Value = (object?)n.LastVisitedAt?.ToString("O") ?? DBNull.Value;
            p["$closed"].Value = (object?)n.ClosedAt?.ToString("O") ?? DBNull.Value;
            p["$scroll"].Value = n.ScrollY;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public void Delete(IEnumerable<long> ids)
    {
        using var tx = _db.BeginTransaction();
        using var cmd = _db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM nodes WHERE id = $id; DELETE FROM window_state WHERE node_id = $id;";
        var p = cmd.Parameters.Add(new SqliteParameter { ParameterName = "$id" });
        foreach (var id in ids)
        {
            p.Value = id;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    // ---- window state ----

    public WindowState LoadWindowState(int windowId)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT node_id, expanded, is_current FROM window_state WHERE window_id = $w";
        cmd.Parameters.AddWithValue("$w", windowId);
        using var r = cmd.ExecuteReader();
        var expanded = new HashSet<long>();
        long? current = null;
        while (r.Read())
        {
            if (r.GetInt32(1) != 0) expanded.Add(r.GetInt64(0));
            if (r.GetInt32(2) != 0) current = r.GetInt64(0);
        }
        return new WindowState(windowId, expanded, current);
    }

    public void SaveWindowState(WindowState state)
    {
        using var tx = _db.BeginTransaction();
        using (var del = _db.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM window_state WHERE window_id = $w";
            del.Parameters.AddWithValue("$w", state.WindowId);
            del.ExecuteNonQuery();
        }
        using var cmd = _db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO window_state (window_id, node_id, expanded, is_current) VALUES ($w, $n, $e, $c)";
        cmd.Parameters.AddWithValue("$w", state.WindowId);
        var pn = cmd.Parameters.Add(new SqliteParameter { ParameterName = "$n" });
        var pe = cmd.Parameters.Add(new SqliteParameter { ParameterName = "$e" });
        var pc = cmd.Parameters.Add(new SqliteParameter { ParameterName = "$c" });
        var ids = new HashSet<long>(state.ExpandedNodeIds);
        if (state.CurrentNodeId is { } cur) ids.Add(cur);
        foreach (var id in ids)
        {
            pn.Value = id;
            pe.Value = state.ExpandedNodeIds.Contains(id) ? 1 : 0;
            pc.Value = id == state.CurrentNodeId ? 1 : 0;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    // ---- site rules ----

    public IReadOnlyList<SiteRule> LoadSiteRules()
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT domain, links_in_place, adblock_paused, popup_policy FROM site_rules";
        using var r = cmd.ExecuteReader();
        var list = new List<SiteRule>();
        while (r.Read())
            list.Add(new SiteRule(r.GetString(0), r.GetInt32(1) != 0, r.GetInt32(2) != 0, (PopupPolicy)r.GetInt32(3)));
        return list;
    }

    public void SaveSiteRule(SiteRule rule)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO site_rules (domain, links_in_place, adblock_paused, popup_policy) VALUES ($d, $l, $a, $p)
            ON CONFLICT(domain) DO UPDATE SET links_in_place=excluded.links_in_place, adblock_paused=excluded.adblock_paused, popup_policy=excluded.popup_policy
            """;
        cmd.Parameters.AddWithValue("$d", rule.Domain);
        cmd.Parameters.AddWithValue("$l", rule.LinksInPlace ? 1 : 0);
        cmd.Parameters.AddWithValue("$a", rule.AdblockPaused ? 1 : 0);
        cmd.Parameters.AddWithValue("$p", (int)rule.PopupPolicy);
        cmd.ExecuteNonQuery();
    }

    // ---- settings ----

    public string? GetSetting(string key)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as string;
    }

    public void SetSetting(string key, string value)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "INSERT INTO settings (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    private void Exec(string sql)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private object? Scalar(string sql)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    public void Dispose() => _db.Dispose();
}
