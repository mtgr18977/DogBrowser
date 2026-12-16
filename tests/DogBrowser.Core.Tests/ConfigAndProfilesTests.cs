using DogBrowser.Core.Config;
using DogBrowser.Core.Profiles;
using DogBrowser.Core.Sites;

namespace DogBrowser.Core.Tests;

public class ConfigAndProfilesTests
{
    private static readonly Dictionary<string, string> Settings = new()
    {
        ["appearance.theme"] = "dark",
        ["appearance.accent"] = "oceano",
        ["appearance.mica"] = "false",
        ["appearance.pages-follow-theme"] = "true",
        ["layout.sidebarWidth"] = "320",
        ["adblock.enabled"] = "true",
        ["search.template"] = "https://www.google.com/search?q={0}",
        ["sync.folder"] = @"G:\Meu Drive\DogBrowser", // device-local: never exported
    };

    [Fact]
    public void Export_is_readable_portuguese_and_round_trips()
    {
        var rules = new[] { new SiteRule("mail.google.com", LinksInPlace: true), new SiteRule("exemplo.com.br", AdblockPaused: true, PopupPolicy: PopupPolicy.AlwaysPage) };
        var text = DogConfig.Export(k => Settings.GetValueOrDefault(k), rules, "Trabalho");

        Assert.Contains("[aparencia]", text);
        Assert.Contains("tema = escuro", text);
        Assert.Contains("mica = não", text);
        Assert.Contains("largura = 320", text);
        Assert.Contains("mail.google.com = links_no_lugar", text);
        Assert.DoesNotContain("Meu Drive", text);

        var back = DogConfig.Parse(text);
        Assert.Empty(back.Warnings);
        foreach (var key in DogConfig.SettingKeys.Where(Settings.ContainsKey))
            Assert.Equal(Settings[key], back.Settings[key]);
        Assert.False(back.Settings.ContainsKey("sync.folder"));
        Assert.Equal(rules.OrderBy(r => r.Domain), back.Sites.OrderBy(r => r.Domain));
    }

    [Fact]
    public void Hand_written_files_are_forgiving()
    {
        var data = DogConfig.Parse("""
            ; comentário
            [Aparência]
            Tema = Claro
            destaque=CEREJA
            mica = ligado
            [Barra lateral]
            largura = 9999
            [bloqueador]
            ligado = talvez
            [futuro]
            coisa = 1
            sem igual
            [sites]
            youtube.com = links_no_lugar, bloqueador_pausado
            ruim.com = voar
            """);

        Assert.Equal("light", data.Settings["appearance.theme"]);
        Assert.Equal("cereja", data.Settings["appearance.accent"]);
        Assert.Equal("true", data.Settings["appearance.mica"]);
        Assert.Equal("640", data.Settings["layout.sidebarWidth"]); // clamped
        Assert.False(data.Settings.ContainsKey("adblock.enabled"));
        var site = Assert.Single(data.Sites);
        Assert.True(site.LinksInPlace && site.AdblockPaused);
        Assert.Equal(4, data.Warnings.Count); // talvez, [futuro] coisa, sem igual, voar
    }

    [Fact]
    public void Registry_starts_with_the_default_profile_in_the_old_folder()
    {
        var root = Directory.CreateTempSubdirectory("dog-prof-").FullName;
        try
        {
            var reg = ProfileRegistry.Load(root);
            var def = Assert.Single(reg.All);
            Assert.True(def.IsDefault);
            Assert.Equal(Path.Combine(root, "Default"), reg.DirectoryOf(def));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Create_rename_link_conf_and_remove_persist()
    {
        var root = Directory.CreateTempSubdirectory("dog-prof-").FullName;
        try
        {
            var reg = ProfileRegistry.Load(root);
            var work = reg.Create("Trabalho Ágil / Cliente", "💼");
            Assert.StartsWith("trabalho-agil-cliente-", work.Id);
            Assert.Equal(Path.Combine(root, "Profiles", work.Id), reg.DirectoryOf(work));
            reg.Update(work with { Name = "Trabalho", ConfPath = @"G:\Meu Drive\dog.conf" });

            var again = ProfileRegistry.Load(root);
            Assert.Equal(2, again.All.Count);
            var loaded = again.Get(work.Id);
            Assert.Equal("💼 Trabalho", loaded.DisplayName);
            Assert.Equal(@"G:\Meu Drive\dog.conf", loaded.ConfPath);
            Assert.True(again.Get("nao-existe").IsDefault);

            Assert.Throws<InvalidOperationException>(() => again.Remove(ProfileRegistry.DefaultId));
            again.Remove(work.Id);
            Assert.Single(ProfileRegistry.Load(root).All);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Broken_or_hostile_registry_falls_back_safely()
    {
        var root = Directory.CreateTempSubdirectory("dog-prof-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "profiles.json"), """[{"Id":"..\\..\\Windows","Name":"x"},{"Id":".","Name":"Pasta de perfis"},{"Id":" ","Name":"Vazio"},{"Id":"ok-1","Name":"Ok"}]""");
            var reg = ProfileRegistry.Load(root);
            Assert.Equal([ProfileRegistry.DefaultId, "ok-1"], reg.All.Select(p => p.Id));

            File.WriteAllText(Path.Combine(root, "profiles.json"), "{ quebrado");
            Assert.Single(ProfileRegistry.Load(root).All);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
