namespace DogBrowser.Core.Navigation;

/// <summary>
/// Which addresses Dog opens on behalf of a page, a sync file or an imported file. Only web
/// addresses: a page must not make Dog open file:// (a \\server\share there leaks the Windows
/// sign-in hash), javascript: or a custom scheme. What the user types is not filtered here.
/// </summary>
public static class UrlSafety
{
    /// <summary>True for an absolute http or https address.</summary>
    public static bool IsWeb(string? url) =>
        !string.IsNullOrWhiteSpace(url)
        && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && uri.Host.Length > 0;

    /// <summary>A web address or about:blank (the empty page a popup starts with).</summary>
    public static bool IsWebOrBlank(string? url) =>
        IsWeb(url) || (url is not null && url.Trim().StartsWith("about:blank", StringComparison.OrdinalIgnoreCase));

    /// <summary>The address when it is safe to keep from an outside source (sync, import), otherwise null.</summary>
    public static string? WebOrNull(string? url) => IsWebOrBlank(url) ? url : null;

    /// <summary>A search template is an http(s) address with {0} where the search goes.</summary>
    public static bool IsValidSearchTemplate(string? template) =>
        template is not null && template.Contains("{0}", StringComparison.Ordinal) && IsWeb(template.Replace("{0}", "dog", StringComparison.Ordinal));

    private static readonly HashSet<string> InternalSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "http", "https", "file", "javascript", "vbscript", "data", "blob", "about", "edge", "chrome",
        "view-source", "filesystem", "ws", "wss", "res", "ms-appx", "ms-appdata",
    };

    /// <summary>
    /// mailto:, zoommtg:, msteams:... An app on the computer opens it, and the web view asks the
    /// user first. False for web, local and script addresses.
    /// </summary>
    public static bool IsExternalApp(string? url) =>
        !string.IsNullOrWhiteSpace(url)
        && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme.Length > 1 // "C:\x" parses with scheme "c"
        && !InternalSchemes.Contains(uri.Scheme);
}
