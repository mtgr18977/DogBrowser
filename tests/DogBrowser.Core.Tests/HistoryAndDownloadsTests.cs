using DogBrowser.Core.Persistence;

namespace DogBrowser.Core.Tests;

public class HistoryAndDownloadsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Visits_are_newest_first_and_merge_within_half_an_hour()
    {
        using var db = SqliteStore.InMemory();
        db.AddVisit("https://a.example/", "A", T0);
        db.AddVisit("https://b.example/", "B", T0.AddMinutes(1));
        db.AddVisit("https://a.example/", "", T0.AddMinutes(10)); // reload: same entry, title kept
        db.AddVisit("https://a.example/", "A de novo", T0.AddHours(2)); // later: new entry

        var all = db.SearchHistory();
        Assert.Equal(["A de novo", "A", "B"], all.Select(e => e.Title));
        Assert.Equal(2, all[1].VisitCount);
        Assert.Equal(T0.AddMinutes(10), all[1].VisitedAt);
    }

    [Fact]
    public void Only_web_addresses_are_recorded()
    {
        using var db = SqliteStore.InMemory();
        db.AddVisit("about:blank", "x", T0);
        db.AddVisit("data:text/html,hi", "x", T0);
        db.AddVisit("file:///C:/x.txt", "x", T0);
        Assert.Empty(db.SearchHistory());
    }

    [Fact]
    public void Title_arrives_later()
    {
        using var db = SqliteStore.InMemory();
        db.AddVisit("https://a.example/", null, T0);
        db.SetHistoryTitle("https://a.example/", "Página A");
        Assert.Equal("Página A", Assert.Single(db.SearchHistory()).Title);
    }

    [Fact]
    public void Search_ignores_accents_and_needs_every_word()
    {
        using var db = SqliteStore.InMemory();
        db.AddVisit("https://saude.example/agenda", "Agenda do Médico", T0);
        db.AddVisit("https://mail.google.com/", "Gmail", T0.AddMinutes(1));

        Assert.Equal("Agenda do Médico", Assert.Single(db.SearchHistory("medico")).Title);
        Assert.Single(db.SearchHistory("AGENDA saude"));
        Assert.Empty(db.SearchHistory("agenda gmail"));
        Assert.Single(db.SearchHistory("google"));
    }

    [Fact]
    public void Delete_and_clear()
    {
        using var db = SqliteStore.InMemory();
        db.AddVisit("https://old.example/", "Velha", T0.AddDays(-100));
        db.AddVisit("https://a.example/", "A", T0.AddHours(-3));
        db.AddVisit("https://b.example/", "B", T0.AddMinutes(-10));
        db.AddVisit("https://c.example/", "C", T0.AddMinutes(-5));

        Assert.Equal(1, db.PurgeHistoryBefore(T0.AddDays(-90)));
        db.DeleteHistoryEntry(db.SearchHistory("c.example")[0].Id);
        Assert.Equal(1, db.ClearHistory(since: T0.AddHours(-1)));
        Assert.Equal("A", Assert.Single(db.SearchHistory()).Title);
        db.ClearHistory();
        Assert.Empty(db.SearchHistory());
    }

    [Theory]
    [InlineData("2026-12-16", "Hoje")]
    [InlineData("2026-12-15", "Ontem")]
    [InlineData("2026-12-14", "segunda-feira, 14 de dezembro")]
    [InlineData("2025-03-02", "domingo, 2 de março de 2025")]
    public void Day_labels_in_portuguese(string day, string expected)
    {
        Assert.Equal(expected, HistoryDays.Label(DateTime.Parse(day), new DateTime(2026, 12, 16, 9, 30, 0)));
    }

    [Fact]
    public void Downloads_round_trip_and_unfinished_ones_become_interrupted()
    {
        using var db = SqliteStore.InMemory();
        var a = db.AddDownload("https://x.example/a.zip", @"C:\Users\p\Downloads\a.zip", 1000, T0);
        var b = db.AddDownload("https://x.example/b.pdf", @"C:\Users\p\Downloads\b.pdf", 0, T0.AddMinutes(1));
        db.UpdateDownload(a, @"C:\Users\p\Downloads\a.zip", 1000, 1000, DownloadState.Completed);
        db.UpdateDownload(b, @"C:\Users\p\Downloads\b (1).pdf", 50, 0, DownloadState.InProgress);

        var list = db.LoadDownloads();
        Assert.Equal([b, a], list.Select(d => d.Id));
        Assert.Equal("b (1).pdf", list[0].FileName);
        Assert.Equal(DownloadState.Completed, list[1].State);

        Assert.Equal(1, db.MarkUnfinishedDownloadsInterrupted());
        var interrupted = db.LoadDownloads()[0];
        Assert.Equal(DownloadState.Interrupted, interrupted.State);
        Assert.NotNull(interrupted.Error);

        Assert.Equal(2, db.ClearFinishedDownloads());
        Assert.Empty(db.LoadDownloads());
    }

    [Fact]
    public void Older_databases_gain_the_new_tables()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dog-v2-{Guid.NewGuid():N}.db");
        try
        {
            using (var db = new SqliteStore(path))
                db.AddVisit("https://a.example/", "A", T0);
            using (var reopened = new SqliteStore(path))
                Assert.Single(reopened.SearchHistory());
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(path) + "*"))
                File.Delete(f);
        }
    }
}
