using System.Globalization;

namespace DogBrowser.Core.Appearance;

/// <summary>Light, dark, or whatever Windows uses.</summary>
public enum ThemeMode
{
    System,
    Light,
    Dark,
}

/// <summary>An RGB color, kept free of any UI framework so the palette can be tested anywhere.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static Rgb Parse(string hex)
    {
        var h = hex.TrimStart('#');
        if (h.Length != 6)
            throw new FormatException($"Expected #RRGGBB, got '{hex}'.");
        return new Rgb(
            byte.Parse(h[0..2], NumberStyles.HexNumber),
            byte.Parse(h[2..4], NumberStyles.HexNumber),
            byte.Parse(h[4..6], NumberStyles.HexNumber));
    }

    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    /// <summary>Relative luminance as defined by WCAG 2.x.</summary>
    public double Luminance
    {
        get
        {
            static double Channel(byte c)
            {
                var s = c / 255.0;
                return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(R) + 0.7152 * Channel(G) + 0.0722 * Channel(B);
        }
    }

    /// <summary>WCAG contrast ratio between two colors, from 1 to 21.</summary>
    public static double Contrast(Rgb a, Rgb b)
    {
        var (hi, lo) = a.Luminance >= b.Luminance ? (a.Luminance, b.Luminance) : (b.Luminance, a.Luminance);
        return (hi + 0.05) / (lo + 0.05);
    }

    /// <summary>This color laid over <paramref name="background"/> at the given opacity.</summary>
    public Rgb Over(Rgb background, double alpha) => new(
        (byte)Math.Round(R * alpha + background.R * (1 - alpha)),
        (byte)Math.Round(G * alpha + background.G * (1 - alpha)),
        (byte)Math.Round(B * alpha + background.B * (1 - alpha)));
}

/// <summary>One accent color, with a shade tuned for each theme.</summary>
public sealed record Accent(string Id, string Name, Rgb Light, Rgb Dark)
{
    public Rgb For(bool dark) => dark ? Dark : Light;
}

/// <summary>The neutral colors of one theme. The accent is the only other color in the UI.</summary>
public sealed record ThemePalette(
    bool IsDark,
    Rgb Window,
    Rgb WindowSolid,
    Rgb Page,
    Rgb Text,
    Rgb MutedText,
    Rgb Field,
    Rgb Divider,
    Rgb Hover)
{
    /// <summary>Opacity of the accent behind the selected page in the tree.</summary>
    public double SelectedAlpha => IsDark ? 0.17 : 0.11;

    /// <summary>The selected row's background: the accent, faint, over the window color.</summary>
    public Rgb SelectedFor(Accent accent) => accent.For(IsDark).Over(Window, SelectedAlpha);

    public static readonly ThemePalette Light = new(
        IsDark: false,
        Window: Rgb.Parse("#EFF1F4"),
        WindowSolid: Rgb.Parse("#F4F4F2"),
        Page: Rgb.Parse("#FFFFFF"),
        Text: Rgb.Parse("#1B1B1A"),
        MutedText: Rgb.Parse("#62625E"),
        Field: Rgb.Parse("#FFFFFF"),
        Divider: Rgb.Parse("#E2E2DE"),
        Hover: Rgb.Parse("#E6E7EA"));

    public static readonly ThemePalette Dark = new(
        IsDark: true,
        Window: Rgb.Parse("#202024"),
        WindowSolid: Rgb.Parse("#1B1B1D"),
        Page: Rgb.Parse("#151517"),
        Text: Rgb.Parse("#EDEDEB"),
        MutedText: Rgb.Parse("#A1A19C"),
        Field: Rgb.Parse("#2A2A2E"),
        Divider: Rgb.Parse("#313135"),
        Hover: Rgb.Parse("#2A2A2E"));

    public static ThemePalette For(bool dark) => dark ? Dark : Light;
}

public static class Accents
{
    public static readonly Accent Caramelo = new("caramelo", "Caramelo", Rgb.Parse("#A35A22"), Rgb.Parse("#E7A465"));
    public static readonly Accent Oceano = new("oceano", "Oceano", Rgb.Parse("#2463C7"), Rgb.Parse("#7DAEF5"));
    public static readonly Accent Floresta = new("floresta", "Floresta", Rgb.Parse("#23754F"), Rgb.Parse("#6CCB9C"));
    public static readonly Accent Lavanda = new("lavanda", "Lavanda", Rgb.Parse("#6C4BC0"), Rgb.Parse("#B39AF0"));
    public static readonly Accent Cereja = new("cereja", "Cereja", Rgb.Parse("#B83A52"), Rgb.Parse("#F28AA0"));
    public static readonly Accent Grafite = new("grafite", "Grafite", Rgb.Parse("#4E5563"), Rgb.Parse("#AEB5C2"));

    public static readonly IReadOnlyList<Accent> All = [Caramelo, Oceano, Floresta, Lavanda, Cereja, Grafite];

    public static Accent Default => Caramelo;

    public static Accent Find(string? id) =>
        All.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Default;
}

/// <summary>
/// The user's appearance choices. Stored as plain key/value settings ("appearance.*"),
/// so they travel with any settings file or sync that copies settings.
/// </summary>
public sealed record AppearanceSettings(
    ThemeMode Theme = ThemeMode.System,
    string AccentId = "caramelo",
    bool Mica = true,
    bool PagesFollowTheme = true)
{
    public const string ThemeKey = "appearance.theme";
    public const string AccentKey = "appearance.accent";
    public const string MicaKey = "appearance.mica";
    public const string PagesKey = "appearance.pages-follow-theme";

    public Accent Accent => Accents.Find(AccentId);

    /// <summary>Whether the UI is dark, given whether Windows is in dark mode.</summary>
    public bool IsDark(bool systemIsDark) => Theme switch
    {
        ThemeMode.Dark => true,
        ThemeMode.Light => false,
        _ => systemIsDark,
    };

    public static AppearanceSettings Load(Func<string, string?> get)
    {
        var d = new AppearanceSettings();
        return new AppearanceSettings(
            Theme: Enum.TryParse<ThemeMode>(get(ThemeKey), ignoreCase: true, out var t) && Enum.IsDefined(t) ? t : d.Theme,
            AccentId: Accents.Find(get(AccentKey)).Id,
            Mica: ParseBool(get(MicaKey), d.Mica),
            PagesFollowTheme: ParseBool(get(PagesKey), d.PagesFollowTheme));
    }

    public void Save(Action<string, string> set)
    {
        set(ThemeKey, Theme.ToString().ToLowerInvariant());
        set(AccentKey, Accent.Id);
        set(MicaKey, Mica ? "true" : "false");
        set(PagesKey, PagesFollowTheme ? "true" : "false");
    }

    private static bool ParseBool(string? value, bool fallback) =>
        bool.TryParse(value, out var b) ? b : fallback;
}
