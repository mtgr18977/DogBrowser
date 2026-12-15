namespace DogBrowser.Core.Navigation;

/// <summary>
/// Turns a URL into the key used to find a page that is already open, so that
/// opening the same address focuses the existing node instead of duplicating it.
/// </summary>
public static class UrlNormalizer
{
    // Query parameters that only track where a click came from. Two URLs that
    // differ only in these are the same page.
    private static readonly HashSet<string> TrackingParams = new(StringComparer.OrdinalIgnoreCase)
    {
        "fbclid", "gclid", "dclid", "gbraid", "wbraid", "msclkid", "mc_cid", "mc_eid",
        "igshid", "yclid", "_hsenc", "_hsmi", "ref_src", "si",
    };

    /// <summary>Returns the normalized key, or null if the URL is not http(s).</summary>
    public static string? Normalize(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            return null;

        var host = uri.IdnHost.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal))
            host = host[4..];

        var path = uri.AbsolutePath;
        if (path.Length > 1 && path.EndsWith('/'))
            path = path.TrimEnd('/');

        var query = NormalizeQuery(uri.Query);
        var port = uri.IsDefaultPort ? "" : ":" + uri.Port;

        // http and https of the same address are treated as one page; the fragment is dropped.
        return $"{host}{port}{path}{query}";
    }

    public static bool AreSamePage(string? a, string? b)
    {
        var na = Normalize(a);
        return na is not null && na == Normalize(b);
    }

    /// <summary>The registrable-ish host used for per-site rules (lowercase, no "www.").</summary>
    public static string? HostOf(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Host.Length == 0)
            return null;
        var host = uri.IdnHost.ToLowerInvariant();
        return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
    }

    private static string NormalizeQuery(string query)
    {
        if (string.IsNullOrEmpty(query) || query == "?")
            return "";
        var kept = query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(pair =>
            {
                var name = pair.Split('=', 2)[0];
                return !name.StartsWith("utm_", StringComparison.OrdinalIgnoreCase) && !TrackingParams.Contains(name);
            })
            .ToList();
        return kept.Count == 0 ? "" : "?" + string.Join('&', kept);
    }
}
