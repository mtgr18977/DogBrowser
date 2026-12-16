using System.Globalization;

namespace DogBrowser.Core.Persistence;

public enum DownloadState
{
    InProgress = 0,
    Paused = 1,
    Completed = 2,
    /// <summary>Failed, cancelled, or cut short when Dog closed.</summary>
    Interrupted = 3,
}

public sealed record DownloadRecord(
    long Id, string Url, string Path, long TotalBytes, long ReceivedBytes,
    DownloadState State, DateTimeOffset StartedAt, string? Error)
{
    /// <summary>The file name, whatever the separator (paths are Windows paths).</summary>
    public string FileName => Path[(Path.LastIndexOfAny(['\\', '/']) + 1)..];
}

public sealed partial class SqliteStore
{
    public long AddDownload(string url, string path, long totalBytes, DateTimeOffset startedAt)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO downloads (url, path, total_bytes, state, started_at) VALUES ($u, $p, $t, 0, $s);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$u", url);
        cmd.Parameters.AddWithValue("$p", path);
        cmd.Parameters.AddWithValue("$t", totalBytes);
        cmd.Parameters.AddWithValue("$s", startedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public void UpdateDownload(long id, string path, long receivedBytes, long totalBytes, DownloadState state, string? error = null)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = """
            UPDATE downloads SET path = $p, received_bytes = $r, total_bytes = $t, state = $st, error = $e WHERE id = $id
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$p", path);
        cmd.Parameters.AddWithValue("$r", receivedBytes);
        cmd.Parameters.AddWithValue("$t", totalBytes);
        cmd.Parameters.AddWithValue("$st", (int)state);
        cmd.Parameters.AddWithValue("$e", (object?)error ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<DownloadRecord> LoadDownloads(int limit = 200)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT id, url, path, total_bytes, received_bytes, state, started_at, error FROM downloads ORDER BY id DESC LIMIT $n";
        cmd.Parameters.AddWithValue("$n", limit);
        using var r = cmd.ExecuteReader();
        var list = new List<DownloadRecord>();
        while (r.Read())
        {
            list.Add(new DownloadRecord(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4),
                (DownloadState)r.GetInt32(5), DateTimeOffset.Parse(r.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal),
                r.IsDBNull(7) ? null : r.GetString(7)));
        }
        return list;
    }

    public void DeleteDownload(long id)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "DELETE FROM downloads WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Removes everything that is not downloading right now. The files stay on disk.</summary>
    public int ClearFinishedDownloads()
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "DELETE FROM downloads WHERE state NOT IN (0, 1)";
        return cmd.ExecuteNonQuery();
    }

    /// <summary>At start-up: downloads that were running when Dog closed cannot be resumed.</summary>
    public int MarkUnfinishedDownloadsInterrupted()
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "UPDATE downloads SET state = 3, error = COALESCE(error, 'O Dog foi fechado durante o download.') WHERE state IN (0, 1)";
        return cmd.ExecuteNonQuery();
    }
}
