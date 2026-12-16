using System.Globalization;
using DogBrowser.Core.Trails;

namespace DogBrowser.Core.Persistence;

/// <summary>A visit to a page. Repeated visits within <see cref="SqliteStore.MergeWindow"/> share one row.</summary>
public sealed record HistoryEntry(long Id, string Url, string Title, DateTimeOffset VisitedAt, int VisitCount)
{
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? Url : Title;
}

public sealed partial class SqliteStore
{
    /// <summary>Visits to the same address closer than this are one entry (reloads, back and forth).</summary>
    public static readonly TimeSpan MergeWindow = TimeSpan.FromMinutes(30);

    /// <summary>Records a visit. Only web addresses are kept (no about:, data:, file:).</summary>
    public void AddVisit(string url, string? title, DateTimeOffset at)
    {
        if (!IsWebUrl(url))
            return;
        using var find = _db.CreateCommand();
        find.CommandText = "SELECT id, visited_at FROM history WHERE url = $u ORDER BY visited_at DESC LIMIT 1";
        find.Parameters.AddWithValue("$u", url);
        long? id = null;
        using (var r = find.ExecuteReader())
        {
            if (r.Read() && at - ParseTime(r.GetString(1)) < MergeWindow)
                id = r.GetInt64(0);
        }

        using var cmd = _db.CreateCommand();
        if (id is { } existing)
        {
            cmd.CommandText = """
                UPDATE history SET visited_at = $at, visit_count = visit_count + 1,
                    title = CASE WHEN $t = '' THEN title ELSE $t END
                WHERE id = $id
                """;
            cmd.Parameters.AddWithValue("$id", existing);
        }
        else
        {
            cmd.CommandText = "INSERT INTO history (url, title, visited_at) VALUES ($u, $t, $at)";
            cmd.Parameters.AddWithValue("$u", url);
        }
        cmd.Parameters.AddWithValue("$t", title ?? "");
        cmd.Parameters.AddWithValue("$at", Time(at));
        cmd.ExecuteNonQuery();
    }

    /// <summary>The page's title often arrives after the visit: put it on the latest entry for that address.</summary>
    public void SetHistoryTitle(string url, string title)
    {
        if (!IsWebUrl(url) || string.IsNullOrWhiteSpace(title))
            return;
        using var cmd = _db.CreateCommand();
        cmd.CommandText = """
            UPDATE history SET title = $t
            WHERE id = (SELECT id FROM history WHERE url = $u ORDER BY visited_at DESC LIMIT 1)
            """;
        cmd.Parameters.AddWithValue("$u", url);
        cmd.Parameters.AddWithValue("$t", title);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Newest first. With a query, every word must appear in the title or address; accents
    /// and case are ignored, as in the Farejadas search.
    /// </summary>
    public IReadOnlyList<HistoryEntry> SearchHistory(string? query = null, int limit = 300)
    {
        var words = TrailSearch.Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT id, url, title, visited_at, visit_count FROM history ORDER BY visited_at DESC LIMIT $n";
        // Filtering happens here, not in SQL: SQLite's LIKE does not fold accents.
        cmd.Parameters.AddWithValue("$n", words.Length == 0 ? limit : 20000);
        using var r = cmd.ExecuteReader();
        var list = new List<HistoryEntry>();
        while (r.Read() && list.Count < limit)
        {
            var e = new HistoryEntry(r.GetInt64(0), r.GetString(1), r.GetString(2), ParseTime(r.GetString(3)), r.GetInt32(4));
            if (words.Length > 0)
            {
                var hay = TrailSearch.Fold(e.Title + " " + e.Url);
                if (!words.All(w => hay.Contains(w, StringComparison.Ordinal)))
                    continue;
            }
            list.Add(e);
        }
        return list;
    }

    public void DeleteHistoryEntry(long id)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "DELETE FROM history WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Clears visits since <paramref name="since"/> ("última hora", "hoje"), or everything when null.</summary>
    public int ClearHistory(DateTimeOffset? since = null)
    {
        using var cmd = _db.CreateCommand();
        if (since is { } s)
        {
            cmd.CommandText = "DELETE FROM history WHERE visited_at >= $s";
            cmd.Parameters.AddWithValue("$s", Time(s));
        }
        else
        {
            cmd.CommandText = "DELETE FROM history";
        }
        return cmd.ExecuteNonQuery();
    }

    public int PurgeHistoryBefore(DateTimeOffset cutoff)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "DELETE FROM history WHERE visited_at < $c";
        cmd.Parameters.AddWithValue("$c", Time(cutoff));
        return cmd.ExecuteNonQuery();
    }

    private static bool IsWebUrl(string? url) =>
        url is not null &&
        (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase));

    // Stored as UTC round-trip text so that text order is time order.
    private static string Time(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseTime(string s) => DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
}

/// <summary>Day headings for the history list: "Hoje", "Ontem", "segunda-feira, 14 de dezembro".</summary>
public static class HistoryDays
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string Label(DateTime localDate, DateTime localToday)
    {
        var d = localDate.Date;
        var today = localToday.Date;
        if (d == today)
            return "Hoje";
        if (d == today.AddDays(-1))
            return "Ontem";
        var format = d.Year == today.Year ? "dddd, d 'de' MMMM" : "dddd, d 'de' MMMM 'de' yyyy";
        return d.ToString(format, PtBr);
    }
}
