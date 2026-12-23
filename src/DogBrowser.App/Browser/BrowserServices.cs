using DogBrowser.Adblock;
using DogBrowser.App.Theming;
using DogBrowser.Core.Navigation;
using DogBrowser.Core.Persistence;
using DogBrowser.Core.Sites;
using DogBrowser.Core.Trails;
using Microsoft.Web.WebView2.Core;

namespace DogBrowser.App.Browser;

/// <summary>Everything one profile shares: the tree, site rules, the ad blocker and the WebView2 environment.</summary>
public sealed class BrowserServices : IDisposable
{
    public BrowserServices(string profileDir)
    {
        ProfileDir = profileDir;
        Directory.CreateDirectory(profileDir);
        Db = new SqliteStore(Path.Combine(profileDir, "dog.db"));
        Trails = new TrailStore(Db);
        Sites = new SiteRuleSet(Db.LoadSiteRules());
        Sites.Changed += (_, rule) => Db.SaveSiteRule(rule);
        Router = new NavigationRouter(Trails, Sites);
        Adblock = new AdblockService(Path.Combine(profileDir, "Adblock"))
        {
            Enabled = Db.GetSetting("adblock.enabled") != "false",
        };
        SearchTemplate = Db.GetSetting("search.template") ?? CommandParser.DefaultSearchTemplate;
        Theme = new ThemeService(Db);

        // Closed pages are kept for undo for 30 days; deletions are remembered for sync for 90.
        Trails.PurgeClosedBefore(DateTimeOffset.UtcNow.AddDays(-30));
        Db.PurgeTombstonesBefore(DateTimeOffset.UtcNow.AddDays(-90));
        // History is kept for 90 days, like most browsers.
        Db.PurgeHistoryBefore(DateTimeOffset.UtcNow.AddDays(-90));
        Downloads = new DownloadController(Db);

        DeviceId = Db.GetSetting("sync.deviceId") ?? Guid.NewGuid().ToString("N")[..12];
        Db.SetSetting("sync.deviceId", DeviceId);
    }

    public string ProfileDir { get; }
    public SqliteStore Db { get; }
    public TrailStore Trails { get; }
    public SiteRuleSet Sites { get; }
    public NavigationRouter Router { get; }
    public AdblockService Adblock { get; }
    public string SearchTemplate { get; set; }
    public ThemeService Theme { get; }
    public DownloadController Downloads { get; }

    /// <summary>The profile this window runs. Throwaway profiles (smoke test, screenshots) have no registry.</summary>
    public DogBrowser.Core.Profiles.ProfileInfo Profile { get; set; } = new(DogBrowser.Core.Profiles.ProfileRegistry.DefaultId, "Pessoal");

    public DogBrowser.Core.Profiles.ProfileRegistry? Profiles { get; init; }

    /// <summary>%LOCALAPPDATA%\DogBrowser, where every profile and profiles.json live.</summary>
    public static string DataRoot =>
        Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "DogBrowser");

    /// <summary>Screenshot mode only: a folder served as https://demo.dogbrowser/.</summary>
    public string? DemoFolder { get; init; }
    public CoreWebView2Environment? Environment { get; private set; }

    /// <summary>Identifies this computer in the sync folder. Never synced.</summary>
    public string DeviceId { get; }

    /// <summary>The synced folder (e.g. G:\Meu Drive\DogBrowser), or null when sync is off. Never synced.</summary>
    public string? SyncFolder
    {
        get => Db.GetSetting("sync.folder") is { Length: > 0 } f ? f : null;
        set => Db.SetSetting("sync.folder", value ?? "");
    }

    public static string DefaultProfileDir =>
        Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "DogBrowser", "Default");

    public async Task<CoreWebView2Environment> GetEnvironmentAsync()
    {
        if (Environment is not null)
            return Environment;
        var options = new CoreWebView2EnvironmentOptions
        {
            // Keep the stock Edge user agent: Google refuses sign-in from customized embedded browsers.
            AreBrowserExtensionsEnabled = true,
        };
        Environment = await CoreWebView2Environment.CreateWithOptionsAsync(
            browserExecutableFolder: null,
            userDataFolder: Path.Combine(ProfileDir, "WebView2"),
            options: options);
        return Environment;
    }

    public void SetSearchTemplate(string template)
    {
        SearchTemplate = template;
        Db.SetSetting("search.template", template);
    }

    public void SetAdblockEnabled(bool enabled)
    {
        Adblock.Enabled = enabled;
        Db.SetSetting("adblock.enabled", enabled ? "true" : "false");
        // Turned back on after days off: bring the lists up to date.
        if (enabled)
            _ = Adblock.StartAsync();
    }

    public void Dispose()
    {
        Adblock.Dispose();
        Db.Dispose();
    }
}
