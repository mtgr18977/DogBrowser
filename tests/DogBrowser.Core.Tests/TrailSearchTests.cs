using DogBrowser.Core.Persistence;
using DogBrowser.Core.Trails;

namespace DogBrowser.Core.Tests;

public class TrailSearchTests
{
    private static (TrailStore Store, TrailNode Head, TrailNode Gmail, TrailNode Doc, TrailNode Tube) Sample()
    {
        var store = new TrailStore(new InMemoryTrailRepository());
        var head = store.CreateTrailhead("Consulta médica");
        var gmail = store.AddChildPage(head.Id, "https://mail.google.com/mail/u/0/", "Caixa de entrada - Gmail");
        var doc = store.AddChildPage(gmail.Id, "https://exemplo.com.br/agenda", "Agenda do Médico");
        var tube = store.AddChildPage(head.Id, "https://www.youtube.com/watch?v=1", "Vídeo sobre saúde");
        return (store, head, gmail, doc, tube);
    }

    [Fact]
    public void Ignores_accents_and_case()
    {
        var (store, head, _, doc, _) = Sample();
        var hits = TrailSearch.Search(store, "MÉDIC");
        Assert.Equal(new[] { doc.Id, head.Id }.Order(), hits.Select(h => h.Node.Id).Order());
    }

    [Fact]
    public void Every_word_must_match_title_or_address()
    {
        var (store, _, _, doc, _) = Sample();
        var hit = Assert.Single(TrailSearch.Search(store, "agenda exemplo"));
        Assert.Equal(doc.Id, hit.Node.Id);
        Assert.Equal(["Consulta médica", "Caixa de entrada - Gmail"], hit.Path);
        Assert.Empty(TrailSearch.Search(store, "agenda youtube"));
    }

    [Fact]
    public void Title_matches_rank_above_address_matches()
    {
        var (store, _, gmail, _, tube) = Sample();
        store.AddChildPage(tube.Id, "https://gmail-tips.example/", "Dicas");
        var hits = TrailSearch.Search(store, "gmail");
        Assert.Equal(gmail.Id, hits[0].Node.Id);
        Assert.Equal(2, hits.Count);
    }

    [Fact]
    public void Closed_pages_come_last_and_are_marked()
    {
        var (store, _, gmail, doc, _) = Sample();
        store.Close(doc.Id);
        var open = store.AddChildPage(gmail.Id, "https://agenda.example/", "Outra agenda");
        var hits = TrailSearch.Search(store, "agenda");
        Assert.Equal([open.Id, doc.Id], hits.Select(h => h.Node.Id));
        Assert.True(hits[1].IsClosed);
        Assert.Single(TrailSearch.Search(store, "agenda", includeClosed: false));
    }

    [Fact]
    public void Empty_query_finds_nothing()
    {
        var (store, _, _, _, _) = Sample();
        Assert.Empty(TrailSearch.Search(store, "   "));
    }

    [Fact]
    public void Next_open_page_follows_sidebar_order_and_wraps()
    {
        var (store, _, gmail, doc, tube) = Sample();
        Assert.Equal(doc.Id, store.NextOpenPage(gmail.Id)!.Id);
        Assert.Equal(tube.Id, store.NextOpenPage(doc.Id)!.Id);
        Assert.Equal(gmail.Id, store.NextOpenPage(tube.Id)!.Id);
        Assert.Equal(tube.Id, store.NextOpenPage(gmail.Id, backwards: true)!.Id);
        Assert.Equal(gmail.Id, store.NextOpenPage(null)!.Id);
    }

    [Fact]
    public void Parent_page_is_the_page_a_link_came_from()
    {
        var (store, _, gmail, doc, tube) = Sample();
        Assert.Equal(gmail.Id, store.ParentPage(doc.Id)!.Id);
        Assert.Null(store.ParentPage(tube.Id)); // parent is the farejada itself
    }
}
