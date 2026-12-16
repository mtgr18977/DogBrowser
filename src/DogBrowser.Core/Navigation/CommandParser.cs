using System.Text.RegularExpressions;

namespace DogBrowser.Core.Navigation;

/// <summary>Turns what the user typed in the command box (Ctrl+L) into a URL.</summary>
public static partial class CommandParser
{
    public const string DefaultSearchTemplate = "https://duckduckgo.com/?q={0}";

    /// <summary>
    /// Returns a URL: the input itself if it is one, "https://" + input if it looks
    /// like a host, otherwise a search with <paramref name="searchTemplate"/>.
    /// </summary>
    public static string ToUrl(string input, string searchTemplate = DefaultSearchTemplate)
    {
        var text = input.Trim();
        if (text.Length == 0)
            return "about:blank";

        if (Uri.TryCreate(text, UriKind.Absolute, out var abs) &&
            abs.Scheme is "http" or "https" or "file" or "about" or "edge")
            return abs.ToString();

        if (!text.Contains(' ') && LooksLikeHost().IsMatch(text))
            return "https://" + text;

        if (!text.Contains(' ') && LocalHost().IsMatch(text))
            return "http://" + text;

        // Replace, not string.Format: a template from the .conf or sync with other braces must not crash the box.
        var template = UrlSafety.IsValidSearchTemplate(searchTemplate) ? searchTemplate : DefaultSearchTemplate;
        return template.Replace("{0}", Uri.EscapeDataString(text), StringComparison.Ordinal);
    }

    // example.com, sub.example.co.uk/path?q=1, 192.168.0.1:8080
    [GeneratedRegex(@"^([\p{L}\p{N}-]+\.)+[\p{L}]{2,}(:\d+)?([/?#].*)?$|^\d{1,3}(\.\d{1,3}){3}(:\d+)?([/?#].*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex LooksLikeHost();

    [GeneratedRegex(@"^localhost(:\d+)?([/?#].*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex LocalHost();
}
