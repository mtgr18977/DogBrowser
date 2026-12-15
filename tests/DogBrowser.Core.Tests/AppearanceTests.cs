using DogBrowser.Core.Appearance;

namespace DogBrowser.Core.Tests;

public class AppearanceTests
{
    public static TheoryData<string, bool> AccentThemes()
    {
        var data = new TheoryData<string, bool>();
        foreach (var a in Accents.All)
        {
            data.Add(a.Id, false);
            data.Add(a.Id, true);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(AccentThemes))]
    public void Accent_is_readable_as_text_on_window_page_and_selected_row(string id, bool dark)
    {
        var p = ThemePalette.For(dark);
        var accent = Accents.Find(id);
        var c = accent.For(dark);

        // WCAG AA for normal text: 4.5:1.
        Assert.True(Rgb.Contrast(c, p.Window) >= 4.5, $"{id} on window: {Rgb.Contrast(c, p.Window):0.00}");
        Assert.True(Rgb.Contrast(c, p.Page) >= 4.5, $"{id} on page: {Rgb.Contrast(c, p.Page):0.00}");
        Assert.True(Rgb.Contrast(p.Text, p.SelectedFor(accent)) >= 7, $"text on {id} selection");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Neutral_text_meets_AA_on_every_surface(bool dark)
    {
        var p = ThemePalette.For(dark);
        foreach (var bg in new[] { p.Window, p.WindowSolid, p.Page, p.Field, p.Hover })
        {
            Assert.True(Rgb.Contrast(p.Text, bg) >= 7);
            Assert.True(Rgb.Contrast(p.MutedText, bg) >= 4.5, $"muted on {bg.ToHex()}: {Rgb.Contrast(p.MutedText, bg):0.00}");
        }
    }

    [Fact]
    public void Six_accents_with_unique_ids()
    {
        Assert.Equal(6, Accents.All.Count);
        Assert.Equal(Accents.All.Count, Accents.All.Select(a => a.Id).Distinct().Count());
    }

    [Fact]
    public void Settings_round_trip_through_key_value_store()
    {
        var store = new Dictionary<string, string>();
        var s = new AppearanceSettings(ThemeMode.Dark, "floresta", Mica: false, PagesFollowTheme: false);
        s.Save((k, v) => store[k] = v);

        Assert.Equal("dark", store[AppearanceSettings.ThemeKey]);
        Assert.Equal(s, AppearanceSettings.Load(store.GetValueOrDefault));
    }

    [Fact]
    public void Missing_or_unknown_values_fall_back_to_defaults()
    {
        var store = new Dictionary<string, string>
        {
            [AppearanceSettings.ThemeKey] = "neon",
            [AppearanceSettings.AccentKey] = "rosa-choque",
            [AppearanceSettings.MicaKey] = "talvez",
        };
        var s = AppearanceSettings.Load(store.GetValueOrDefault);
        Assert.Equal(new AppearanceSettings(), s);
        Assert.Equal(Accents.Caramelo, s.Accent);
    }

    [Theory]
    [InlineData(ThemeMode.System, false, false)]
    [InlineData(ThemeMode.System, true, true)]
    [InlineData(ThemeMode.Light, true, false)]
    [InlineData(ThemeMode.Dark, false, true)]
    public void Theme_mode_resolves_against_windows(ThemeMode mode, bool systemDark, bool expected) =>
        Assert.Equal(expected, new AppearanceSettings(mode).IsDark(systemDark));
}
