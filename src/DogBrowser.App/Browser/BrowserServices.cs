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

        // Closed pages are kept for undo for 30 days.
        Trails.PurgeClosedBefore(DateTimeOffset.UtcNow.AddDays(-30));
    }

    public string ProfileDir { get; }
    public SqliteStore Db { get; }
    public TrailStore Trails { get; }
    public SiteRuleSet Sites { get; }
    public NavigationRouter Router { get; }
    public AdblockService Adblock { get; }
    public string SearchTemplate { get; }
    public ThemeService Theme { get; }

    /// <summary>Screenshot mode only: a folder served as https://demo.dogbrowser/.</summary>
    public string? DemoFolder { get; init; }
    public CoreWebView2Environment? Environment { get; private set; }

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

    public void SetAdblockEnabled(bool enabled)
    {
        Adblock.Enabled = enabled;
        Db.SetSetting("adblock.enabled", enabled ? "true" : "false");
    }

    public void Dispose()
    {
        Adblock.Dispose();
        Db.Dispose();
    }
}
