using DogBrowser.Core.Appearance;
using DogBrowser.Core.Persistence;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace DogBrowser.App.Theming;

/// <summary>
/// Owns the app's colors. Every themed surface uses one of the brushes below, and a
/// change of theme or accent only rewrites their colors, so the UI updates in place
/// without rebuilding anything.
/// </summary>
public sealed class ThemeService
{
    private readonly SqliteStore _db;
    private readonly UISettings _ui = new();

    // Our own surfaces.
    public SolidColorBrush Window { get; } = new();
    public SolidColorBrush Page { get; } = new();
    public SolidColorBrush Text { get; } = new();
    public SolidColorBrush Muted { get; } = new();
    public SolidColorBrush Field { get; } = new();
    public SolidColorBrush Divider { get; } = new();
    public SolidColorBrush Hover { get; } = new();
    public SolidColorBrush Accent { get; } = new();
    public SolidColorBrush AccentSecondary { get; } = new();
    public SolidColorBrush AccentTertiary { get; } = new();
    public SolidColorBrush OnAccent { get; } = new();
    public SolidColorBrush Selected { get; } = new();

    public ThemeService(SqliteStore db)
    {
        _db = db;
        Settings = AppearanceSettings.Load(db.GetSetting);
        // Windows switched light/dark: matters only when following the system.
        _ui.ColorValuesChanged += (_, _) => SystemThemeChanged?.Invoke(this, EventArgs.Empty);
        Recolor();
    }

    public AppearanceSettings Settings { get; private set; }

    /// <summary>Raised on a background thread when Windows changes light/dark.</summary>
    public event EventHandler? SystemThemeChanged;

    /// <summary>Raised after the brushes changed.</summary>
    public event EventHandler? Changed;

    public bool SystemIsDark
    {
        get
        {
            var bg = _ui.GetColorValue(UIColorType.Background);
            return bg.R + bg.G + bg.B < 384;
        }
    }

    public bool IsDark => Settings.IsDark(SystemIsDark);
    public ThemePalette Palette => ThemePalette.For(IsDark);
    public ElementTheme ElementTheme => IsDark ? ElementTheme.Dark : ElementTheme.Light;

    public void Update(AppearanceSettings settings)
    {
        if (settings == Settings)
            return;
        Settings = settings;
        settings.Save((key, value) => _db.SetSetting(key, value));
        Refresh();
    }

    /// <summary>
    /// Re-reads the appearance.* settings, e.g. after sync brought them from another computer.
    /// </summary>
    public void ReloadFromStore()
    {
        var loaded = AppearanceSettings.Load(_db.GetSetting);
        if (loaded == Settings)
            return;
        Settings = loaded;
        Refresh();
    }

    /// <summary>Re-reads the system theme and recolors.</summary>
    public void Refresh()
    {
        Recolor();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Puts our brushes in the application's resources, under our own names and under the
    /// names WinUI's controls look up (tree selection, accent fills, text fields), for both
    /// themes. Call once, before the first window loads.
    /// </summary>
    public void Install(ResourceDictionary resources)
    {
        resources["DogWindowBrush"] = Window;
        resources["DogPageBrush"] = Page;
        resources["DogTextBrush"] = Text;
        resources["DogMutedBrush"] = Muted;
        resources["DogFieldBrush"] = Field;
        resources["DogDividerBrush"] = Divider;
        resources["DogHoverBrush"] = Hover;
        resources["DogAccentBrush"] = Accent;
        resources["DogSelectedBrush"] = Selected;

        // Colors read once by some control templates: right at startup, at least.
        var accent = ToColor(Settings.Accent.For(IsDark));
        foreach (var key in new[] { "SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorLight2", "SystemAccentColorLight3",
                     "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3" })
            resources[key] = accent;

        var overrides = new Dictionary<string, Brush>
        {
            ["TreeViewItemBackgroundSelected"] = Selected,
            ["TreeViewItemBackgroundSelectedPointerOver"] = Selected,
            ["TreeViewItemBackgroundSelectedPressed"] = Selected,
            ["TreeViewItemBackgroundPointerOver"] = Hover,
            ["AccentFillColorDefaultBrush"] = Accent,
            ["AccentFillColorSecondaryBrush"] = AccentSecondary,
            ["AccentFillColorTertiaryBrush"] = AccentTertiary,
            ["AccentTextFillColorPrimaryBrush"] = Accent,
            ["AccentTextFillColorSecondaryBrush"] = Accent,
            ["AccentTextFillColorTertiaryBrush"] = Accent,
            ["TextOnAccentFillColorPrimaryBrush"] = OnAccent,
            ["TextControlBackground"] = Field,
            ["TextControlBackgroundPointerOver"] = Field,
            ["TextControlBorderBrushFocused"] = Accent,
            // Checked toggle buttons and switches: follow the accent live, not the one at startup.
            ["ToggleButtonBackgroundChecked"] = Accent,
            ["ToggleButtonBackgroundCheckedPointerOver"] = AccentSecondary,
            ["ToggleButtonBackgroundCheckedPressed"] = AccentTertiary,
            ["ToggleButtonBorderBrushChecked"] = Accent,
            ["ToggleButtonBorderBrushCheckedPointerOver"] = AccentSecondary,
            ["ToggleButtonBorderBrushCheckedPressed"] = AccentTertiary,
            ["ToggleButtonForegroundChecked"] = OnAccent,
            ["ToggleButtonForegroundCheckedPointerOver"] = OnAccent,
            ["ToggleButtonForegroundCheckedPressed"] = OnAccent,
            ["ToggleSwitchFillOn"] = Accent,
            ["ToggleSwitchFillOnPointerOver"] = AccentSecondary,
            ["ToggleSwitchFillOnPressed"] = AccentTertiary,
            ["ToggleSwitchStrokeOn"] = Accent,
            ["ToggleSwitchKnobFillOn"] = OnAccent,
            ["ToggleSwitchKnobFillOnPointerOver"] = OnAccent,
            ["ToggleSwitchKnobFillOnPressed"] = OnAccent,
            ["TextControlBorderBrush"] = Divider,
            ["TextControlBorderBrushPointerOver"] = Divider,
        };
        // Top-level keys win over the merged XamlControlsResources; ThemeDictionaries added from
        // code at run time are not consulted, so set both.
        foreach (var (key, brush) in overrides)
            resources[key] = brush;
        foreach (var themeKey in new[] { "Default", "Light", "Dark" })
        {
            if (!resources.ThemeDictionaries.TryGetValue(themeKey, out var existing) || existing is not ResourceDictionary dict)
            {
                dict = new ResourceDictionary();
                resources.ThemeDictionaries[themeKey] = dict;
            }
            foreach (var (key, brush) in overrides)
                dict[key] = brush;
        }
    }

    private void Recolor()
    {
        var dark = IsDark;
        var p = ThemePalette.For(dark);
        var a = Settings.Accent;
        Window.Color = ToColor(Settings.Mica ? p.Window : p.WindowSolid);
        Page.Color = ToColor(p.Page);
        Text.Color = ToColor(p.Text);
        Muted.Color = ToColor(p.MutedText);
        Field.Color = ToColor(p.Field);
        Divider.Color = ToColor(p.Divider);
        Hover.Color = ToColor(p.Hover);
        Accent.Color = ToColor(a.For(dark));
        AccentSecondary.Color = ToColor(a.For(dark), 0xE6);
        AccentTertiary.Color = ToColor(a.For(dark), 0xCC);
        OnAccent.Color = dark ? ToColor(p.Page) : Microsoft.UI.Colors.White;
        Selected.Color = ToColor(p.SelectedFor(a));
    }

    public static Color ToColor(Rgb c, byte alpha = 0xFF) => Color.FromArgb(alpha, c.R, c.G, c.B);
}
