using DogBrowser.Core.Navigation;
using DogBrowser.Core.Persistence;
using DogBrowser.Core.Trails;

namespace DogBrowser.Core.Tests;

public class UrlSafetyTests
{
    [Theory]
    [InlineData("https://example.com", true)]
    [InlineData("http://example.com/a?b=1", true)]
    [InlineData("file:///C:/Users/x/secret.txt", false)]
    [InlineData(@"file://attacker.example/share/x", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("data:text/html,<b>x</b>", false)]
    [InlineData("ms-settings:privacy", false)]
    [InlineData("about:blank", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_web_addresses_count_as_web(string? url, bool expected) => Assert.Equal(expected, UrlSafety.IsWeb(url));

    [Theory]
    [InlineData("mailto:a@b.com", true)]
    [InlineData("zoommtg://zoom.us/join?confno=1", true)]
    [InlineData("https://example.com", false)]
    [InlineData("file:///C:/x", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("data:text/html,x", false)]
    public void External_apps_are_recognized(string url, bool expected) => Assert.Equal(expected, UrlSafety.IsExternalApp(url));

    [Theory]
    [InlineData("https://duckduckgo.com/?q={0}", true)]
    [InlineData("https://www.google.com/search?q={0}&hl={lang}", true)]
    [InlineData("https://example.com/", false)] // no {0}
    [InlineData("javascript:alert('{0}')", false)]
    [InlineData("file:///C:/x?{0}", false)]
    public void Search_templates_must_be_web_with_a_slot(string template, bool expected) =>
        Assert.Equal(expected, UrlSafety.IsValidSearchTemplate(template));

    [Fact]
    public void A_template_with_other_braces_does_not_crash_the_command_box()
    {
        // string.Format used to throw FormatException on "{lang}".
        Assert.Equal("https://www.google.com/search?q=p%C3%A3o%20caseiro&hl={lang}",
            CommandParser.ToUrl("pão caseiro", "https://www.google.com/search?q={0}&hl={lang}"));
    }

    [Fact]
    public void A_bad_template_falls_back_to_the_default_search()
    {
        Assert.Equal("https://duckduckgo.com/?q=dog%20browser", CommandParser.ToUrl("dog browser", "javascript:alert('{0}')"));
        Assert.Equal("https://duckduckgo.com/?q=dog%20browser", CommandParser.ToUrl("dog browser", "https://example.com/"));
    }

    [Theory]
    [InlineData("https://www.example.com/a", "example.com")]
    [InlineData("https://pão.com.br/", "pão.com.br")]
    [InlineData("https://xn--po-sia.com.br/", "pão.com.br")]
    [InlineData("https://\u0430pple.com/", "xn--pple-43d.com")] // Cyrillic "а"
    [InlineData("https://xn--pple-43d.com/", "xn--pple-43d.com")]
    public void Look_alike_hosts_show_as_punycode(string url, string expected) => Assert.Equal(expected, SiteDisplay.Host(url));

    [Fact]
    public void Markdown_import_keeps_only_web_links()
    {
        var store = new TrailStore(new InMemoryTrailRepository());
        var head = store.CreateTrailhead("Importado");
        var top = MarkdownTrails.Import(store, head.Id, """
            - [Bom](https://example.com)
            - [Arquivo](file:///C:/Users/x/segredo.txt)
            - [Script](javascript:alert(1))
            """);
        Assert.Equal(3, top.Count);
        Assert.Equal("https://example.com", top[0].Url);
        Assert.All(top.Skip(1), n => { Assert.Equal(NodeKind.Folder, n.Kind); Assert.Null(n.Url); });
        Assert.Equal("Arquivo", top[1].Title);
    }

    [Fact]
    public void A_sync_file_cannot_plant_local_or_script_addresses()
    {
        var store = new TrailStore(new InMemoryTrailRepository());
        var now = DateTimeOffset.UtcNow;
        RemoteNode Page(string uid, string url, string? icon = null) => new(uid, null, 1, NodeKind.Page, uid, url, null, null, icon, now, null, now);
        store.ApplyRemote([Page("a", "https://example.com", "https://example.com/favicon.ico"), Page("b", "file://attacker.example/share/x", @"file://attacker.example/share/x.ico"), Page("c", "javascript:alert(1)")], []);

        var byTitle = store.GetChildren(null).ToDictionary(n => n.Title);
        Assert.Equal("https://example.com", byTitle["a"].Url);
        Assert.Null(byTitle["b"].Url);
        Assert.Null(byTitle["c"].Url);
        Assert.Equal("https://example.com/favicon.ico", byTitle["a"].FaviconUrl);
        Assert.Null(byTitle["b"].FaviconUrl);
    }

    [Fact(Timeout = 5000)]
    public async Task A_title_full_of_backslashes_does_not_hang_the_markdown_import()
    {
        // The old link pattern backtracked exponentially on "[\\\..." without a closing bracket.
        var store = new TrailStore(new InMemoryTrailRepository());
        var head = store.CreateTrailhead("Importado");
        var line = "- [" + new string('\\', 40) + "x";
        var top = await Task.Run(() => MarkdownTrails.Import(store, head.Id, line), TestContext.Current.CancellationToken);
        Assert.Single(top);
    }
}
