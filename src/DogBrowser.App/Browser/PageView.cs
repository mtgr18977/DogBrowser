using System.Text.Json;
using DogBrowser.Adblock;
using DogBrowser.Core.Navigation;
using DogBrowser.Core.Reader;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace DogBrowser.App.Browser;

/// <summary>What a page needs from the window that shows it.</summary>
public interface IPageHost
{
    void OnLinkRequested(PageView page, string url, LinkModifiers modifiers);
    void OnNewWindowRequested(PageView page, CoreWebView2NewWindowRequestedEventArgs args);
    void OnPageCommand(PageView page, string command);
    void OnPageStateChanged(PageView page);
    void OnPageCloseRequested(PageView page);
    void OnFullScreenChanged(PageView page, bool fullScreen);
    void OnReaderSettingsChanged(PageView page);
}

/// <summary>
/// A live web view for one page node. Created on demand and thrown away when the
/// pool evicts it; the node keeps URL, title, icon and scroll position.
/// </summary>
public sealed class PageView : IDisposable
{
    private readonly BrowserServices _services;
    private readonly IPageHost _host;
    private string? _scriptId;
    private string? _mainFrameUrl;
    private CosmeticResources? _cosmetic;
    private double _restoreScrollY;
    private bool _disposed;
    private readonly LinkRateLimiter _linkLimiter = new(count: 8, per: TimeSpan.FromSeconds(3));

    public PageView(long nodeId, BrowserServices services, IPageHost host)
    {
        NodeId = nodeId;
        _services = services;
        _host = host;
        View = new WebView2
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Visibility = Visibility.Collapsed,
        };
    }

    public long NodeId { get; }
    public WebView2 View { get; }
    public CoreWebView2? Core => _disposed ? null : View.CoreWebView2;

    /// <summary>Requests blocked on the current document.</summary>
    public int BlockedCount { get; private set; }

    public bool IsAudible => Core?.IsDocumentPlayingAudio ?? false;

    /// <summary>The reading mode is showing over this page.</summary>
    public bool IsReaderOpen { get; private set; }

    /// <summary>The current document looks like an article (Readability's quick check after it loaded).</summary>
    public bool LooksReadable { get; private set; }

    public async Task InitializeAsync(string url, double scrollY)
    {
        _restoreScrollY = scrollY;
        await _services.StartWebViewAsync(View);
        if (_disposed)
            return;
        var core = View.CoreWebView2;

        core.Settings.IsStatusBarEnabled = true;
        core.Settings.IsZoomControlEnabled = true;
        core.Settings.IsGeneralAutofillEnabled = true;
        core.Settings.IsPasswordAutosaveEnabled = !_services.IsPrivate;
        ApplyColorScheme();
        if (_services.DemoFolder is { } demo)
            core.SetVirtualHostNameToFolderMapping(ScreenshotDemoHost, demo, CoreWebView2HostResourceAccessKind.Allow);

        await RefreshPageScriptAsync();

        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += OnWebResourceRequested;
        core.NavigationStarting += OnNavigationStarting;
        core.NavigationCompleted += OnNavigationCompleted;
        core.SourceChanged += (_, e) =>
        {
            UpdateNode(url: core.Source);
            // Web apps (YouTube, Gmail) change page without a new document: still a visit.
            if (!e.IsNewDocument && _services.DemoFolder is null)
                _services.Db.AddVisit(core.Source, null, DateTimeOffset.UtcNow);
        };
        core.DocumentTitleChanged += (_, _) =>
        {
            UpdateNode(title: core.DocumentTitle);
            _services.Db.SetHistoryTitle(core.Source, core.DocumentTitle);
        };
        _services.Downloads.Attach(core);
        // The tree downloads icons outside the web view, which leaves them in the Windows cache.
        if (!_services.IsPrivate)
            core.FaviconChanged += (_, _) => UpdateNode(favicon: core.FaviconUri);
        core.WebMessageReceived += OnWebMessageReceived;
        core.NewWindowRequested += (_, e) => _host.OnNewWindowRequested(this, e);
        core.WindowCloseRequested += (_, _) => _host.OnPageCloseRequested(this);
        core.ContainsFullScreenElementChanged += (_, _) => _host.OnFullScreenChanged(this, core.ContainsFullScreenElement);
        core.IsDocumentPlayingAudioChanged += (_, _) => _host.OnPageStateChanged(this);
        core.HistoryChanged += (_, _) => _host.OnPageStateChanged(this);
        core.ProcessFailed += (_, e) =>
        {
            if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                core.Reload();
        };

        core.Navigate(string.IsNullOrWhiteSpace(url) ? "about:blank" : url);
    }

    /// <summary>Re-registers the page script, e.g. after a site rule changed. Applies from the next load.</summary>
    public async Task RefreshPageScriptAsync()
    {
        if (Core is not { } core)
            return;
        if (_scriptId is not null)
            core.RemoveScriptToExecuteOnDocumentCreated(_scriptId);
        _scriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(PageScript.Build(_services.Sites, _services.Adblock.Enabled));
    }

    public const string ScreenshotDemoHost = "demo.dogbrowser";

    /// <summary>
    /// Tells sites which theme to use (prefers-color-scheme): the browser's own, or the
    /// system's when the user turned that off. One setting for the whole profile.
    /// </summary>
    public void ApplyColorScheme()
    {
        if (Core is not { } core)
            return;
        var theme = _services.Theme;
        core.Profile.PreferredColorScheme = !theme.Settings.PagesFollowTheme ? CoreWebView2PreferredColorScheme.Auto
            : theme.IsDark ? CoreWebView2PreferredColorScheme.Dark
            : CoreWebView2PreferredColorScheme.Light;
    }

    public void Navigate(string url) => Core?.Navigate(url);
    public void Reload() => Core?.Reload();
    public bool CanGoBack => Core?.CanGoBack == true;
    public void GoBack() { if (Core is { CanGoBack: true } c) c.GoBack(); }
    public void GoForward() { if (Core is { CanGoForward: true } c) c.GoForward(); }

    public async Task SaveScrollAsync()
    {
        if (Core is not { } core)
            return;
        try
        {
            var json = await core.ExecuteScriptAsync("window.scrollY");
            if (double.TryParse(json, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y))
                _services.Trails.SetScroll(NodeId, y);
        }
        catch (Exception) { /* page gone */ }
    }

    // ---- events ----

    private void OnNavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs e)
    {
        _mainFrameUrl = e.Uri;
        if (!e.IsRedirected)
        {
            BlockedCount = 0;
            _cosmetic = null;
            IsReaderOpen = false; // a new document has no reading view
            LooksReadable = false;
            _host.OnPageStateChanged(this);
        }
    }

    private async void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_services.Trails.Get(NodeId) is not null)
            _services.Trails.MarkVisited(NodeId);
        if (e.IsSuccess && _services.DemoFolder is null)
            _services.Db.AddVisit(sender.Source, sender.DocumentTitle, DateTimeOffset.UtcNow);
        if (_restoreScrollY > 0 && e.IsSuccess)
        {
            var y = _restoreScrollY;
            _restoreScrollY = 0;
            try { await sender.ExecuteScriptAsync($"window.scrollTo(0, {y.ToString(System.Globalization.CultureInfo.InvariantCulture)})"); }
            catch (Exception) { }
        }
        if (e.IsSuccess && sender.Source.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            try { LooksReadable = await sender.ExecuteScriptAsync(ReaderScript.IsReaderable) == "true"; }
            catch (Exception) { LooksReadable = false; }
            _host.OnPageStateChanged(this);
        }
    }

    // ---- reading mode ----

    /// <summary>Opens the reading view over the page, or closes it.</summary>
    public async Task ToggleReaderAsync()
    {
        if (Core is not { } core || !core.Source.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            return;
        var theme = _services.Theme;
        var script = ReaderScript.Toggle(ReaderSettings.Load(_services.Db.GetSetting), theme.IsDark, theme.Settings.Accent);
        try
        {
            var result = await core.ExecuteScriptAsync(script);
            IsReaderOpen = result == "\"opened\"";
        }
        catch (Exception)
        {
            IsReaderOpen = false;
        }
        _host.OnPageStateChanged(this);
    }

    /// <summary>Recolors an open reading view after the theme or the reading settings changed.</summary>
    public async Task RefreshReaderAsync()
    {
        if (!IsReaderOpen || Core is not { } core)
            return;
        var theme = _services.Theme;
        try { await core.ExecuteScriptAsync(ReaderScript.Update(ReaderSettings.Load(_services.Db.GetSetting), theme.IsDark, theme.Settings.Accent)); }
        catch (Exception) { /* page gone */ }
    }

    private void OnWebResourceRequested(CoreWebView2 sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var uri = e.Request.Uri;
        if (!uri.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            return;
        var page = sender.Source;
        if (_services.Sites.For(page).AdblockPaused)
            return;

        string type;
        if (e.ResourceContext == CoreWebView2WebResourceContext.Document)
        {
            if (uri == _mainFrameUrl)
                return; // never block the page the user asked for
            type = "subdocument";
        }
        else
        {
            type = RequestTypes.FromWebView2Context(e.ResourceContext.ToString());
        }

        var result = _services.Adblock.Check(uri, page, type);
        if (!result.ShouldBlock)
            return;

        var env = _services.Environment!;
        e.Response = result.Decision == BlockDecision.Redirect && DataUrl.TryDecode(result.RedirectDataUrl, out var mime, out var bytes)
            ? env.CreateWebResourceResponse(new MemoryStream(bytes).AsRandomAccessStream(), 200, "OK",
                // The usual ad tags ask for their script with crossorigin="anonymous": without this header it would not run.
                $"Content-Type: {mime}\r\nAccess-Control-Allow-Origin: *")
            : env.CreateWebResourceResponse(null, 204, "No Content", "");
        BlockedCount++;
        _host.OnPageStateChanged(this);
    }

    private async void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var msg = doc.RootElement;
            switch (msg.GetProperty("type").GetString())
            {
                case "link":
                    // Any page can post this message, not only our click handler: accept web
                    // addresses only, and not a flood of them (a page must not fill the tree).
                    var linkUrl = msg.GetProperty("url").GetString();
                    if (!UrlSafety.IsWeb(linkUrl) || !_linkLimiter.TryTake())
                        return;
                    var mods = LinkModifiers.None;
                    if (msg.GetProperty("ctrl").GetBoolean()) mods |= LinkModifiers.Ctrl;
                    if (msg.GetProperty("shift").GetBoolean()) mods |= LinkModifiers.Shift;
                    if (msg.GetProperty("alt").GetBoolean()) mods |= LinkModifiers.Alt;
                    _host.OnLinkRequested(this, linkUrl!, mods);
                    break;

                case "command":
                    _host.OnPageCommand(this, msg.GetProperty("command").GetString()!);
                    break;

                case "reader": // closed from inside the page (Esc, the × button)
                    IsReaderOpen = msg.GetProperty("open").GetBoolean();
                    _host.OnPageStateChanged(this);
                    break;

                case "reader-prefs":
                    if (!IsReaderOpen)
                        return; // only the reading view's own panel sends this
                    var prefs = ReaderSettings.FromValues(
                        msg.GetProperty("theme").GetString(),
                        msg.GetProperty("font").GetString(),
                        msg.GetProperty("size").TryGetInt32(out var size) ? size : null,
                        msg.GetProperty("width").GetString());
                    prefs.Save((key, value) => _services.Db.SetSetting(key, value));
                    _host.OnReaderSettingsChanged(this);
                    break;

                case "cosmetic":
                    // The rules of the page actually loaded, not of an address the page claims.
                    var pageUrl = sender.Source;
                    if (_services.Sites.For(pageUrl).AdblockPaused)
                        return;
                    var res = _services.Adblock.GetCosmeticResources(pageUrl);
                    _cosmetic = res;
                    if (PageScript.InsertHideRules(res.HideSelectors) is { Length: > 0 } css)
                        await sender.ExecuteScriptAsync(css);
                    if (res.InjectedScript.Length > 0)
                        await sender.ExecuteScriptAsync("try{" + res.InjectedScript + "\n}catch(e){}");
                    break;

                case "classes":
                    if (_cosmetic is not { GenericHide: false } cosmetic)
                        return;
                    // Page input: cap how much one message can make the ad blocker work.
                    var classes = msg.GetProperty("classes").EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length is > 0 and <= 256).Take(5000).ToList();
                    var ids = msg.GetProperty("ids").EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length is > 0 and <= 256).Take(5000).ToList();
                    var selectors = _services.Adblock.GetHiddenClassIdSelectors(classes, ids, cosmetic.Exceptions);
                    if (PageScript.InsertHideRules(selectors) is { Length: > 0 } generic)
                        await sender.ExecuteScriptAsync(generic);
                    break;
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            // Malformed message from a page: ignore.
        }
    }

    private void UpdateNode(string? url = null, string? title = null, string? favicon = null)
    {
        if (_disposed || _services.Trails.Get(NodeId) is null)
            return;
        if (url is not null && !url.StartsWith("http", StringComparison.OrdinalIgnoreCase) && url != "about:blank")
            url = null;
        _services.Trails.UpdatePage(NodeId, url, title, favicon);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        View.Close();
    }
}

internal static class DataUrl
{
    /// <summary>Decodes "data:mime;base64,payload" as returned by the ad blocker for redirect rules.</summary>
    public static bool TryDecode(string? url, out string mime, out byte[] bytes)
    {
        mime = "application/octet-stream";
        bytes = [];
        if (url is null || !url.StartsWith("data:", StringComparison.Ordinal))
            return false;
        var comma = url.IndexOf(',');
        if (comma < 0)
            return false;
        var meta = url[5..comma];
        var payload = url[(comma + 1)..];
        var isBase64 = meta.EndsWith(";base64", StringComparison.Ordinal);
        mime = (isBase64 ? meta[..^7] : meta) is { Length: > 0 } m ? m : "text/plain";
        try
        {
            bytes = isBase64 ? Convert.FromBase64String(payload) : System.Text.Encoding.UTF8.GetBytes(Uri.UnescapeDataString(payload));
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

/// <summary>Lets through at most <c>count</c> events in any window of <c>per</c>.</summary>
internal sealed class LinkRateLimiter(int count, TimeSpan per)
{
    private readonly Queue<DateTime> _times = new();

    public bool TryTake()
    {
        var now = DateTime.UtcNow;
        while (_times.Count > 0 && now - _times.Peek() > per)
            _times.Dequeue();
        if (_times.Count >= count)
            return false;
        _times.Enqueue(now);
        return true;
    }
}
