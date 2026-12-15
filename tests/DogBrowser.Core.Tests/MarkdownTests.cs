using DogBrowser.Core.Persistence;
using DogBrowser.Core.Trails;

namespace DogBrowser.Core.Tests;

public class MarkdownTests
{
    [Fact]
    public void Export_then_import_preserves_structure()
    {
        var store = new TrailStore(new InMemoryTrailRepository());
        var head = store.CreateTrailhead("Pesquisa");
        var a = store.AddChildPage(head.Id, "https://a.com", "Página [A]");
        store.AddChildPage(a.Id, "https://a.com/1", "A1");
        store.AddChildPage(head.Id, "https://b.com", "B");

        var md = MarkdownTrails.Export(store, head.Id);
        Assert.Equal("""
            - Pesquisa
              - [Página \[A\]](https://a.com)
                - [A1](https://a.com/1)
              - [B](https://b.com)

            """.Replace("\r\n", "\n"), md);

        var target = store.CreateTrailhead("Importado");
        var top = MarkdownTrails.Import(store, target.Id, md);
        var folder = Assert.Single(top);
        Assert.Equal(NodeKind.Folder, folder.Kind);
        var pages = store.GetChildren(folder.Id);
        Assert.Equal(["Página [A]", "B"], pages.Select(p => p.Title));
        Assert.Equal("https://a.com/1", store.GetChildren(pages[0].Id).Single().Url);
    }

    [Fact]
    public void Import_accepts_obsidian_and_notion_style_lists()
    {
        var store = new TrailStore(new InMemoryTrailRepository());
        var head = store.CreateTrailhead("X");
        var md = "# Links\n\n* [ ] [Tarefa](https://todo.com)\n\t* https://bare.com\n1. Pasta\n   - [Dentro](https://in.com)\n";
        var top = MarkdownTrails.Import(store, head.Id, md);
        Assert.Equal(2, top.Count);
        Assert.Equal("https://bare.com", store.GetChildren(top[0].Id).Single().Url);
        Assert.Equal("Dentro", store.GetChildren(top[1].Id).Single().Title);
    }
}
