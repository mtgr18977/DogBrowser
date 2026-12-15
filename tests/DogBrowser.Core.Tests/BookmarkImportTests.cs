using DogBrowser.Core.Import;
using DogBrowser.Core.Persistence;
using DogBrowser.Core.Trails;

namespace DogBrowser.Core.Tests;

public class BookmarkImportTests
{
    private const string ChromeJson = """
        {
          "checksum": "x",
          "roots": {
            "bookmark_bar": {
              "children": [
                { "name": "Gmail", "type": "url", "url": "https://mail.google.com/" },
                { "name": "Trabalho", "type": "folder", "children": [
                  { "name": "Claude", "type": "url", "url": "https://claude.ai/" },
                  { "name": "Config", "type": "url", "url": "chrome://settings/" }
                ] },
                { "name": "Vazia", "type": "folder", "children": [] }
              ],
              "name": "Bookmarks bar", "type": "folder"
            },
            "other": { "children": [ { "name": "YouTube", "type": "url", "url": "https://www.youtube.com/" } ], "name": "Other bookmarks", "type": "folder" },
            "synced": { "children": [], "name": "Mobile bookmarks", "type": "folder" }
          },
          "version": 1
        }
        """;

    [Fact]
    public void Chromium_file_keeps_folders_and_skips_internal_and_empty_ones()
    {
        var roots = BookmarkImport.ParseChromium(ChromeJson);

        Assert.Equal(["Barra de favoritos", "Outros favoritos"], roots.Select(r => r.Title));
        var bar = roots[0];
        Assert.Equal(["Gmail", "Trabalho"], bar.Children.Select(c => c.Title));
        var work = Assert.Single(bar.Children, c => c.IsFolder);
        Assert.Equal("https://claude.ai/", Assert.Single(work.Children).Url);
        Assert.Equal(3, roots.Sum(r => r.CountLinks()));
    }

    [Fact]
    public void Import_builds_a_trailhead_with_folders_and_pages()
    {
        var store = new TrailStore(new InMemoryTrailRepository());
        var head = BookmarkImport.Import(store, BookmarkImport.ParseChromium(ChromeJson), "Favoritos do Chrome");

        Assert.NotNull(head);
        Assert.Equal(NodeKind.Trailhead, head.Kind);
        var top = store.GetChildren(head.Id);
        Assert.Equal(["Barra de favoritos", "Outros favoritos"], top.Select(n => n.Title));
        Assert.All(top, n => Assert.Equal(NodeKind.Folder, n.Kind));
        var bar = store.GetChildren(top[0].Id);
        Assert.Equal(NodeKind.Page, bar[0].Kind);
        Assert.Equal("https://mail.google.com/", bar[0].Url);
        Assert.Equal("Claude", Assert.Single(store.GetChildren(bar[1].Id)).Title);
    }

    [Fact]
    public void Import_of_nothing_creates_nothing()
    {
        var store = new TrailStore(new InMemoryTrailRepository());
        var before = store.GetChildren(null).Count;

        Assert.Null(BookmarkImport.Import(store, [], "Favoritos"));
        Assert.Equal(before, store.GetChildren(null).Count);
    }

    [Fact]
    public void Exported_html_is_parsed_with_nesting_and_entities()
    {
        const string html = """
            <!DOCTYPE NETSCAPE-Bookmark-file-1>
            <META HTTP-EQUIV="Content-Type" CONTENT="text/html; charset=UTF-8">
            <TITLE>Bookmarks</TITLE>
            <H1>Bookmarks</H1>
            <DL><p>
                <DT><H3 ADD_DATE="1" PERSONAL_TOOLBAR_FOLDER="true">Barra de favoritos</H3>
                <DL><p>
                    <DT><A HREF="https://fastmail.com/" ADD_DATE="1" ICON="data:image/png;base64,AAA">Fastmail &amp; cia</A>
                    <DT><H3>Notícias</H3>
                    <DL><p>
                        <DT><A HREF="https://example.com/?a=1&amp;b=2">Exemplo</A>
                        <DT><A HREF="javascript:alert(1)">Bookmarklet</A>
                    </DL><p>
                </DL><p>
                <DT><A HREF="https://www.youtube.com/">YouTube</A>
            </DL><p>
            """;

        var items = BookmarkImport.ParseHtml(html);

        Assert.Equal(["Barra de favoritos", "YouTube"], items.Select(i => i.Title));
        var bar = items[0];
        Assert.Equal("Fastmail & cia", bar.Children[0].Title);
        var news = bar.Children[1];
        Assert.Equal("Notícias", news.Title);
        Assert.Equal("https://example.com/?a=1&b=2", Assert.Single(news.Children).Url);
    }

    [Fact]
    public void Finds_profiles_of_installed_browsers_with_their_names()
    {
        var dir = Directory.CreateTempSubdirectory("dog-bm-");
        try
        {
            var chrome = Path.Combine(dir.FullName, "Google", "Chrome", "User Data");
            Directory.CreateDirectory(Path.Combine(chrome, "Default"));
            Directory.CreateDirectory(Path.Combine(chrome, "Profile 2"));
            Directory.CreateDirectory(Path.Combine(chrome, "System Profile"));
            File.WriteAllText(Path.Combine(chrome, "Default", "Bookmarks"), ChromeJson);
            File.WriteAllText(Path.Combine(chrome, "Profile 2", "Bookmarks"), ChromeJson);
            File.WriteAllText(Path.Combine(chrome, "Local State"),
                """{"profile":{"info_cache":{"Default":{"name":"Pessoal"},"Profile 2":{"name":"Trabalho"}}}}""");
            var edge = Path.Combine(dir.FullName, "Microsoft", "Edge", "User Data", "Default");
            Directory.CreateDirectory(edge); // no Bookmarks file: not listed

            var sources = BookmarkImport.FindSources(dir.FullName);

            Assert.Equal(["Google Chrome (Pessoal)", "Google Chrome (Trabalho)"], sources.Select(s => s.DisplayName));
            Assert.Equal(3, BookmarkImport.ParseFile(sources[1].BookmarksPath).Sum(b => b.CountLinks()));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
