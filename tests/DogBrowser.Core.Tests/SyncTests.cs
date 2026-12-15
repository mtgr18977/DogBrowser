using DogBrowser.Core.Persistence;
using DogBrowser.Core.Sites;
using DogBrowser.Core.Sync;
using DogBrowser.Core.Trails;

namespace DogBrowser.Core.Tests;

public class SyncTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dog-sync-").FullName;
    private readonly ManualClock _clock = new();
    private readonly List<IDisposable> _disposables = new();

    private sealed record Device(TrailStore Trails, SiteRuleSet Sites, SqliteStore Db, FolderSync Sync);

    private Device NewDevice(string id)
    {
        var db = SqliteStore.InMemory();
        _disposables.Add(db);
        var trails = new TrailStore(db, _clock);
        var sites = new SiteRuleSet(db.LoadSiteRules());
        sites.Changed += (_, r) => db.SaveSiteRule(r);
        return new Device(trails, sites, db, new FolderSync(_folder, id, id.ToUpperInvariant(), trails, sites, db, _clock));
    }

    private void Tick() => _clock.Advance(TimeSpan.FromSeconds(1));

    [Fact]
    public void Tree_written_on_one_computer_appears_on_the_other()
    {
        var a = NewDevice("a");
        var b = NewDevice("b");
        var head = a.Trails.CreateTrailhead("Pesquisa");
        var page = a.Trails.AddChildPage(head.Id, "https://a.com", "A");
        a.Trails.AddChildPage(page.Id, "https://a.com/1", "A1");
        a.Sync.Push();

        var reloaded = 0;
        b.Trails.Reloaded += (_, _) => reloaded++;
        var result = b.Sync.Pull();

        Assert.Equal(1, result.Devices);
        Assert.Equal(3, result.Merged);
        Assert.Equal(1, reloaded);
        var bHead = b.Trails.All.Single(n => n.Title == "Pesquisa");
        var bPage = b.Trails.GetChildren(bHead.Id).Single();
        Assert.Equal("A1", b.Trails.GetChildren(bPage.Id).Single().Title);
        Assert.Equal(bPage.Id, b.Trails.FindOpenPageByUrl("https://a.com")!.Id);

        // Pulling again changes nothing.
        Assert.False(b.Sync.Pull().ChangedAnything);
    }

    [Fact]
    public void Most_recent_change_wins_both_ways()
    {
        var a = NewDevice("a");
        var b = NewDevice("b");
        var head = a.Trails.CreateTrailhead("H");
        var page = a.Trails.AddChildPage(head.Id, "https://x.com", "Original");
        a.Sync.Push();
        b.Sync.Pull();
        var bPage = b.Trails.All.Single(n => n.Url == "https://x.com");

        Tick();
        a.Trails.Rename(page.Id, "Older edit");
        Tick();
        b.Trails.Rename(bPage.Id, "Newer edit");
        a.Sync.Push();
        b.Sync.Push();

        a.Sync.Pull();
        b.Sync.Pull();
        Assert.Equal("Newer edit", a.Trails.Get(page.Id)!.Title);
        Assert.Equal("Newer edit", b.Trails.Get(bPage.Id)!.Title);
    }

    [Fact]
    public void Moves_closes_and_reopens_travel()
    {
        var a = NewDevice("a");
        var b = NewDevice("b");
        var head = a.Trails.CreateTrailhead("H");
        var p1 = a.Trails.AddChildPage(head.Id, "https://1.com");
        var p2 = a.Trails.AddChildPage(head.Id, "https://2.com");
        a.Sync.Push();
        b.Sync.Pull();

        Tick();
        a.Trails.Move(p2.Id, p1.Id, 0);
        a.Trails.Close(p1.Id);
        a.Sync.Push();
        b.Sync.Pull();

        var b1 = b.Trails.All.Single(n => n.Url == "https://1.com");
        var b2 = b.Trails.All.Single(n => n.Url == "https://2.com");
        Assert.Equal(b1.Id, b2.ParentId);
        Assert.False(b1.IsOpen);
        Assert.False(b2.IsOpen);
        Assert.Equal(b1.Id, b.Trails.ReopenLastClosed()!.Id);
    }

    [Fact]
    public void Deletions_propagate_through_tombstones_and_are_not_resurrected()
    {
        var a = NewDevice("a");
        var b = NewDevice("b");
        var head = a.Trails.CreateTrailhead("H");
        var gone = a.Trails.AddChildPage(head.Id, "https://gone.com");
        a.Trails.AddChildPage(gone.Id, "https://gone.com/child");
        a.Sync.Push();
        b.Sync.Pull();
        b.Sync.Push(); // b's file now also lists the pages

        Tick();
        a.Trails.Delete(gone.Id);
        a.Sync.Push();

        a.Sync.Pull(); // b's older copy must not bring them back
        Assert.Null(a.Trails.FindOpenPageByUrl("https://gone.com"));
        Assert.Single(a.Trails.All);

        b.Sync.Pull();
        Assert.Single(b.Trails.All);
        Assert.Equal(2, b.Trails.Tombstones.Count);
    }

    [Fact]
    public void Concurrent_moves_that_would_make_a_cycle_keep_the_local_place()
    {
        var a = NewDevice("a");
        var b = NewDevice("b");
        var head = a.Trails.CreateTrailhead("H");
        var x = a.Trails.AddChildPage(head.Id, "https://x.com");
        var y = a.Trails.AddChildPage(head.Id, "https://y.com");
        a.Sync.Push();
        b.Sync.Pull();
        var bx = b.Trails.All.Single(n => n.Url == "https://x.com");
        var by = b.Trails.All.Single(n => n.Url == "https://y.com");

        Tick();
        a.Trails.Move(x.Id, y.Id, 0); // a: x under y
        b.Trails.Move(by.Id, bx.Id, 0); // b: y under x
        a.Sync.Push();
        b.Sync.Push();
        a.Sync.Pull();
        b.Sync.Pull();

        foreach (var trails in new[] { a.Trails, b.Trails })
        {
            foreach (var n in trails.All)
                Assert.DoesNotContain(trails.GetAncestors(n.Id), anc => anc.Id == n.Id);
            Assert.Equal(3, trails.All.Count(n => n.IsOpen));
        }
    }

    [Fact]
    public void Site_rules_and_settings_sync_but_device_settings_do_not()
    {
        var a = NewDevice("a");
        var b = NewDevice("b");
        a.Sites.Set(new SiteRule("news.example.com", LinksInPlace: true, AdblockPaused: true));
        a.Db.SetSetting("search.template", "https://example.com/?q={0}", _clock.GetUtcNow());
        a.Db.SetSetting("sync.folder", @"G:\Meu Drive\DogBrowser", _clock.GetUtcNow());
        a.Db.SetSetting("appearance.accent", "oceano", _clock.GetUtcNow());
        a.Sync.Push();

        var changedSettings = new List<string>();
        b.Sync.SettingChanged += (_, s) => changedSettings.Add(s.Key);
        var result = b.Sync.Pull();

        Assert.Equal(1, result.SiteRules);
        Assert.True(b.Sites.For("https://news.example.com/x").AdblockPaused);
        Assert.True(new SiteRuleSet(b.Db.LoadSiteRules()).For("news.example.com").LinksInPlace); // persisted
        Assert.Equal("https://example.com/?q={0}", b.Db.GetSetting("search.template"));
        Assert.Null(b.Db.GetSetting("sync.folder"));
        Assert.Equal("oceano", b.Db.GetSetting("appearance.accent"));
        Assert.Equal(["appearance.accent", "search.template"], changedSettings.Order());
    }

    [Fact]
    public void Ignores_own_file_broken_files_and_unknown_formats()
    {
        var a = NewDevice("a");
        a.Trails.CreateTrailhead("Mine");
        a.Sync.Push();
        File.WriteAllText(Path.Combine(_folder, "dog-broken.json"), "{ not json");
        File.WriteAllText(Path.Combine(_folder, "dog-future.json"), """{"format":"dogbrowser-sync/99","deviceId":"future"}""");
        File.WriteAllText(Path.Combine(_folder, "notes.json"), "{}");

        var result = a.Sync.Pull();
        Assert.Equal(0, result.Devices);
        Assert.Equal(2, result.Unreadable);
        Assert.Single(a.Trails.All);
        Assert.False(a.Sync.IsOtherDeviceFile(a.Sync.OwnFile));
        Assert.True(a.Sync.IsOtherDeviceFile(Path.Combine(_folder, "dog-b.json")));
        Assert.False(a.Sync.IsOtherDeviceFile(Path.Combine(_folder, ".dog-b.tmp")));
    }

    [Fact]
    public void Push_is_atomic_and_leaves_no_temp_file()
    {
        var a = NewDevice("a");
        a.Trails.CreateTrailhead("H");
        a.Sync.Push();
        a.Sync.Push();
        Assert.Equal(["dog-a.json"], Directory.GetFiles(_folder).Select(Path.GetFileName));
        Assert.NotNull(SyncDocument.Parse(File.ReadAllText(a.Sync.OwnFile)));
    }

    [Fact]
    public void Existing_databases_get_stable_ids_on_upgrade()
    {
        var path = Path.Combine(_folder, "old.db");
        string uid;
        using (var db = new SqliteStore(path))
        {
            var store = new TrailStore(db);
            uid = store.EnsureTrailhead().Uid;
            Assert.Equal(32, uid.Length);
        }
        using (var db = new SqliteStore(path))
            Assert.Equal(uid, new TrailStore(db).All.Single().Uid);
    }

    [Fact]
    public void Detects_google_drive_folder()
    {
        var root = Directory.CreateTempSubdirectory("gdrive-").FullName;
        try
        {
            Assert.Null(FolderSync.DetectGoogleDriveFolder([root]));
            Directory.CreateDirectory(Path.Combine(root, "Meu Drive"));
            Assert.Equal(Path.Combine(root, "Meu Drive", "DogBrowser"), FolderSync.DetectGoogleDriveFolder([root]));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    public void Dispose()
    {
        foreach (var d in _disposables)
            d.Dispose();
        Directory.Delete(_folder, recursive: true);
    }
}
