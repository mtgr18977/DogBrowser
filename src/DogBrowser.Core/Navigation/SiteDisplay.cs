using System.Globalization;

namespace DogBrowser.Core.Navigation;

/// <summary>How a site's name is shown to the user (title strip, popup windows).</summary>
public static class SiteDisplay
{
    private static readonly IdnMapping Idn = new();

    /// <summary>
    /// The host without "www.". Accented Latin names show as typed ("pão.com.br"); a name with
    /// other scripts shows as punycode ("xn--pple-43d.com"), so "аpple.com" with a Cyrillic "а"
    /// cannot pass for apple.com.
    /// </summary>
    public static string Host(Uri uri)
    {
        var ascii = uri.IdnHost.ToLowerInvariant();
        string shown;
        try
        {
            var unicode = Idn.GetUnicode(ascii);
            shown = unicode.All(IsAsciiOrLatin) ? unicode : ascii;
        }
        catch (ArgumentException)
        {
            shown = ascii;
        }
        return shown.StartsWith("www.", StringComparison.Ordinal) ? shown[4..] : shown;
    }

    public static string? Host(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? Host(uri) : null;

    private static bool IsAsciiOrLatin(char c) =>
        c < 0x80
        || (c >= 0x00C0 && c <= 0x024F && c != 0x00D7 && c != 0x00F7) // Latin-1 letters, Latin Extended-A/B
        || (c >= 0x1E00 && c <= 0x1EFF); // Latin Extended Additional
}
