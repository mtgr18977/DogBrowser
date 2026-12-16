using System.Globalization;
using DogBrowser.Core.Appearance;

namespace DogBrowser.Core.Reader;

/// <summary>The reading-mode page colors. Auto follows the browser's light or dark theme.</summary>
public enum ReaderTheme
{
    Auto,
    Light,
    Sepia,
    Dark,
}

public enum ReaderFont
{
    Serif,
    Sans,
}

/// <summary>How wide the text column is (line length).</summary>
public enum ReaderWidth
{
    Narrow,
    Medium,
    Wide,
}

/// <summary>The colors of the reading page, chosen for long reading (WCAG AAA for the text).</summary>
public sealed record ReaderColors(bool IsDark, Rgb Background, Rgb Text, Rgb Muted, Rgb Link, Rgb Divider, Rgb Surface);

/// <summary>
/// The user's reading-mode choices. Stored as plain settings ("reader.*") so they travel
/// with sync and the .conf file, like the appearance settings.
/// </summary>
public sealed record ReaderSettings(
    ReaderTheme Theme = ReaderTheme.Auto,
    ReaderFont Font = ReaderFont.Serif,
    int Size = ReaderSettings.DefaultSize,
    ReaderWidth Width = ReaderWidth.Medium)
{
    public const string ThemeKey = "reader.theme";
    public const string FontKey = "reader.font";
    public const string SizeKey = "reader.size";
    public const string WidthKey = "reader.width";

    public const int MinSize = 14;
    public const int MaxSize = 32;
    public const int DefaultSize = 20;

    /// <summary>Longest line, in "ch" (about the width of one character).</summary>
    public int MaxLineCh => Width switch
    {
        ReaderWidth.Narrow => 56,
        ReaderWidth.Wide => 84,
        _ => 68,
    };

    public ReaderSettings Normalized() => this with
    {
        Theme = Enum.IsDefined(Theme) ? Theme : ReaderTheme.Auto,
        Font = Enum.IsDefined(Font) ? Font : ReaderFont.Serif,
        Width = Enum.IsDefined(Width) ? Width : ReaderWidth.Medium,
        Size = Math.Clamp(Size, MinSize, MaxSize),
    };

    public static ReaderSettings Load(Func<string, string?> get)
    {
        var d = new ReaderSettings();
        return new ReaderSettings(
            Theme: ParseEnum(get(ThemeKey), d.Theme),
            Font: ParseEnum(get(FontKey), d.Font),
            Size: int.TryParse(get(SizeKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : d.Size,
            Width: ParseEnum(get(WidthKey), d.Width)).Normalized();
    }

    public void Save(Action<string, string> set)
    {
        var n = Normalized();
        set(ThemeKey, n.Theme.ToString().ToLowerInvariant());
        set(FontKey, n.Font.ToString().ToLowerInvariant());
        set(SizeKey, n.Size.ToString(CultureInfo.InvariantCulture));
        set(WidthKey, n.Width.ToString().ToLowerInvariant());
    }

    /// <summary>Reads the choices the reading page sends back (same names as the settings).</summary>
    public static ReaderSettings FromValues(string? theme, string? font, int? size, string? width)
    {
        var d = new ReaderSettings();
        return new ReaderSettings(ParseEnum(theme, d.Theme), ParseEnum(font, d.Font), size ?? d.Size, ParseEnum(width, d.Width)).Normalized();
    }

    /// <summary>The page colors for this theme; links use the browser's accent.</summary>
    public ReaderColors ColorsFor(bool appIsDark, Accent accent)
    {
        var theme = Theme == ReaderTheme.Auto ? (appIsDark ? ReaderTheme.Dark : ReaderTheme.Light) : Theme;
        var (dark, bg, text, muted, divider, surface) = theme switch
        {
            ReaderTheme.Dark => (true, Rgb.Parse("#151517"), Rgb.Parse("#E4E4E1"), Rgb.Parse("#A1A19C"), Rgb.Parse("#313135"), Rgb.Parse("#202024")),
            ReaderTheme.Sepia => (false, Rgb.Parse("#F5EDDC"), Rgb.Parse("#3A2E22"), Rgb.Parse("#6B5A45"), Rgb.Parse("#E2D6BE"), Rgb.Parse("#EDE2CB")),
            _ => (false, Rgb.Parse("#FFFFFF"), Rgb.Parse("#1B1B1A"), Rgb.Parse("#62625E"), Rgb.Parse("#E2E2DE"), Rgb.Parse("#F4F4F2")),
        };
        var link = EnsureContrast(accent.For(dark), bg, 4.5, dark);
        return new ReaderColors(dark, bg, text, muted, link, divider, surface);
    }

    /// <summary>Moves a color toward black (light page) or white (dark page) until it reads on the background.</summary>
    internal static Rgb EnsureContrast(Rgb color, Rgb background, double ratio, bool darkBackground)
    {
        var target = darkBackground ? new Rgb(255, 255, 255) : new Rgb(0, 0, 0);
        var c = color;
        for (var alpha = 0.05; Rgb.Contrast(c, background) < ratio && alpha <= 1; alpha += 0.05)
            c = target.Over(color, alpha);
        return c;
    }

    private static T ParseEnum<T>(string? value, T fallback) where T : struct, Enum =>
        Enum.TryParse<T>(value, ignoreCase: true, out var v) && Enum.IsDefined(v) && !int.TryParse(value, out _) ? v : fallback;
}
