using DogBrowser.Core.Appearance;
using DogBrowser.Core.Config;
using DogBrowser.Core.Reader;
using DogBrowser.Core.Sync;

namespace DogBrowser.Core.Tests;

public class ReaderTests
{
    [Fact]
    public void Defaults_when_nothing_is_saved()
    {
        var s = ReaderSettings.Load(_ => null);
        Assert.Equal(new ReaderSettings(), s);
        Assert.Equal(ReaderTheme.Auto, s.Theme);
        Assert.Equal(ReaderFont.Serif, s.Font);
        Assert.Equal(ReaderSettings.DefaultSize, s.Size);
        Assert.Equal(68, s.MaxLineCh);
    }

    [Fact]
    public void Save_and_load_round_trip()
    {
        var store = new Dictionary<string, string>();
        var s = new ReaderSettings(ReaderTheme.Sepia, ReaderFont.Sans, 24, ReaderWidth.Wide);
        s.Save((k, v) => store[k] = v);

        Assert.Equal("sepia", store[ReaderSettings.ThemeKey]);
        Assert.Equal("sans", store[ReaderSettings.FontKey]);
        Assert.Equal("24", store[ReaderSettings.SizeKey]);
        Assert.Equal("wide", store[ReaderSettings.WidthKey]);
        Assert.Equal(s, ReaderSettings.Load(store.GetValueOrDefault));
    }

    [Theory]
    [InlineData("99", ReaderSettings.MaxSize)]
    [InlineData("2", ReaderSettings.MinSize)]
    [InlineData("abc", ReaderSettings.DefaultSize)]
    public void Size_is_clamped(string raw, int expected) =>
        Assert.Equal(expected, ReaderSettings.Load(k => k == ReaderSettings.SizeKey ? raw : null).Size);

    [Fact]
    public void Junk_values_from_the_page_fall_back_to_defaults()
    {
        var s = ReaderSettings.FromValues("roxo", "7", 1000, "<script>");
        Assert.Equal(new ReaderSettings(Size: ReaderSettings.MaxSize), s);
        Assert.Equal(new ReaderSettings(ReaderTheme.Dark, ReaderFont.Sans, 18, ReaderWidth.Narrow), ReaderSettings.FromValues("dark", "SANS", 18, "narrow"));
    }

    [Theory]
    [InlineData(ReaderTheme.Light, false)]
    [InlineData(ReaderTheme.Sepia, false)]
    [InlineData(ReaderTheme.Dark, false)]
    [InlineData(ReaderTheme.Auto, false)]
    [InlineData(ReaderTheme.Auto, true)]
    public void Text_and_links_are_readable_with_every_accent(ReaderTheme theme, bool appDark)
    {
        foreach (var accent in Accents.All)
        {
            var c = new ReaderSettings(theme).ColorsFor(appDark, accent);
            Assert.True(Rgb.Contrast(c.Text, c.Background) >= 7, $"{theme} text");
            Assert.True(Rgb.Contrast(c.Muted, c.Background) >= 4.5, $"{theme} muted");
            Assert.True(Rgb.Contrast(c.Link, c.Background) >= 4.5, $"{theme} {accent.Id} link: {Rgb.Contrast(c.Link, c.Background):0.00}");
            Assert.True(Rgb.Contrast(c.Text, c.Surface) >= 7, $"{theme} text on surface");
        }
    }

    [Fact]
    public void Auto_follows_the_browser_theme()
    {
        Assert.True(new ReaderSettings().ColorsFor(true, Accents.Default).IsDark);
        Assert.False(new ReaderSettings().ColorsFor(false, Accents.Default).IsDark);
        Assert.False(new ReaderSettings(ReaderTheme.Sepia).ColorsFor(true, Accents.Default).IsDark);
    }

    [Fact]
    public void Reader_settings_sync_and_go_in_the_conf_file()
    {
        Assert.True(FolderSync.IsSyncedSetting(ReaderSettings.ThemeKey));
        Assert.True(FolderSync.IsSyncedSetting(ReaderSettings.SizeKey));

        var settings = new Dictionary<string, string>();
        new ReaderSettings(ReaderTheme.Sepia, ReaderFont.Sans, 22, ReaderWidth.Narrow).Save((k, v) => settings[k] = v);
        var text = DogConfig.Export(settings.GetValueOrDefault, []);
        Assert.Contains("[leitura]", text);
        Assert.Contains("tema = sepia", text);
        Assert.Contains("fonte = sem_serifa", text);
        Assert.Contains("tamanho = 22", text);
        Assert.Contains("largura = estreita", text);

        var back = DogConfig.Parse(text);
        Assert.Empty(back.Warnings);
        Assert.Equal(settings, back.Settings.Where(kv => kv.Key.StartsWith("reader.", StringComparison.Ordinal)).ToDictionary());
    }

    [Fact]
    public void Hand_written_reading_section_accepts_accents_and_spaces()
    {
        var data = DogConfig.Parse("""
            [Leitura]
            tema = Sépia
            fonte = sem serifa
            tamanho = 50
            largura = média
            [barra lateral]
            largura = 300
            """);
        Assert.Empty(data.Warnings);
        Assert.Equal("sepia", data.Settings["reader.theme"]);
        Assert.Equal("sans", data.Settings["reader.font"]);
        Assert.Equal("32", data.Settings["reader.size"]);
        Assert.Equal("medium", data.Settings["reader.width"]);
        Assert.Equal("300", data.Settings["layout.sidebarWidth"]);
    }
}
