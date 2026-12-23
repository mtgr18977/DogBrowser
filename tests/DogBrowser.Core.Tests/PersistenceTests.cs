using DogBrowser.Core.Persistence;
using DogBrowser.Core.Sites;
using DogBrowser.Core.Trails;

namespace DogBrowser.Core.Tests;

public class PersistenceTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"dog-{Guid.NewGuid():N}.db");

    [Fact]
    public void Sqlite_round_trips_tree_window_state_and_rules()
    {
        long headId, pageId;
        using (var db = new SqliteStore(_path))
        {
            var store = new TrailStore(db);
            var head = store.EnsureTrailhead();
            var page = store.AddChildPage(head.Id, "https://example.com", "Exemplo");
            store.SetEmoji(page.Id, "🐕");
            store.SetScroll(page.Id, 420);
            store.Close(store.AddChildPage(page.Id, "https://closed.com").Id);
            headId = head.Id;
            pageId = page.Id;

            db.SaveWindowState(new WindowState(1, new HashSet<long> { headId }, pageId));
            db.SaveSiteRule(new SiteRule("example.com", LinksInPlace: true, AdblockPaused: true, PopupPolicy.AlwaysPopup));
            db.SetSetting("search", "https://example.com/?q={0}");
        }

        using (var db = new SqliteStore(_path))
        {
            var store = new TrailStore(db);
            var page = store.Get(pageId)!;
            Assert.Equal("🐕 Exemplo", page.DisplayTitle);
            Assert.Equal(420, page.ScrollY);
            Assert.Empty(store.GetChildren(pageId));
            Assert.Single(store.GetChildren(pageId, includeClosed: true));

            var ws = db.LoadWindowState(1);
            Assert.Equal(pageId, ws.CurrentNodeId);
            Assert.Contains(headId, ws.ExpandedNodeIds);
            Assert.DoesNotContain(pageId, ws.ExpandedNodeIds);

            var rule = new SiteRuleSet(db.LoadSiteRules()).For("https://www.example.com/x");
            Assert.True(rule.AdblockPaused);
            Assert.Equal(PopupPolicy.AlwaysPopup, rule.PopupPolicy);
            Assert.Equal("https://example.com/?q={0}", db.GetSetting("search"));
        }
    }

    [Fact]
    public void Delete_removes_rows()
    {
        using var db = new SqliteStore(_path);
        var store = new TrailStore(db);
        var head = store.EnsureTrailhead();
        var p = store.AddChildPage(head.Id, "https://a.com");
        store.AddChildPage(p.Id, "https://a.com/1");
        store.Delete(p.Id);
        Assert.Single(db.LoadAll());
    }

    [Fact]
    public void Private_store_takes_the_settings_and_writes_nothing()
    {
        using (var none = SqliteStore.Private(_path))
            Assert.Empty(none.LoadSettings());
        Assert.False(File.Exists(_path));

        using var normal = new SqliteStore(_path);
        normal.SetSetting("appearance.theme", "dark");
        foreach (var key in new[] { "sync.folder", "sync.deviceId", "conf.syncedAt", "update.auto" })
            normal.SetSetting(key, "x");
        normal.SaveSiteRule(new SiteRule("example.com", AdblockPaused: true));
        new TrailStore(normal).EnsureTrailhead();

        using var store = SqliteStore.Private(_path);
        Assert.Equal("appearance.theme", Assert.Single(store.LoadSettings()).Key);
        Assert.True(Assert.Single(store.LoadSiteRules()).AdblockPaused);
        Assert.Empty(store.LoadAll());
        store.SetSetting("appearance.theme", "light");
        Assert.Equal("dark", normal.GetSetting("appearance.theme"));
    }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }
}
