using DogBrowser.Core.Persistence;
using DogBrowser.Core.Trails;

namespace DogBrowser.Core.Tests;

public class TrailStoreTests
{
    private readonly InMemoryTrailRepository _repo = new();
    private TrailStore NewStore() => new(_repo);

    [Fact]
    public void Children_grow_in_browse_order()
    {
        var s = NewStore();
        var head = s.EnsureTrailhead();
        var a = s.AddChildPage(head.Id, "https://a.com");
        var b = s.AddChildPage(head.Id, "https://b.com");
        var a1 = s.AddChildPage(a.Id, "https://a.com/1");

        Assert.Equal([a.Id, b.Id], s.GetChildren(head.Id).Select(n => n.Id));
        Assert.Equal([a1.Id], s.GetChildren(a.Id).Select(n => n.Id));
        Assert.Equal(head.Id, s.GetTrailheadOf(a1.Id)!.Id);
    }

    [Fact]
    public void Sibling_goes_right_after_source()
    {
        var s = NewStore();
        var head = s.EnsureTrailhead();
        var a = s.AddChildPage(head.Id, "https://a.com");
        var c = s.AddChildPage(head.Id, "https://c.com");
        var b = s.AddSiblingPage(a.Id, "https://b.com");
        Assert.Equal(["https://a.com", "https://b.com", "https://c.com"], s.GetChildren(head.Id).Select(n => n.Url));
    }

    [Fact]
    public void Many_inserts_between_two_nodes_keep_order()
    {
        var s = NewStore();
        var head = s.EnsureTrailhead();
        var first = s.AddChildPage(head.Id, "https://first.com");
        s.AddChildPage(head.Id, "https://last.com");
        // Always insert right after "first": forces repeated halving and a rebalance.
        for (var i = 0; i < 80; i++)
            s.AddSiblingPage(first.Id, $"https://x{i}.com");
        var urls = s.GetChildren(head.Id).Select(n => n.Url).ToList();
        Assert.Equal("https://first.com", urls[0]);
        Assert.Equal("https://x79.com", urls[1]);
        Assert.Equal("https://x0.com", urls[^2]);
        Assert.Equal("https://last.com", urls[^1]);
    }

    [Fact]
    public void Close_hides_subtree_and_undo_restores_it()
    {
        var s = NewStore();
        var head = s.EnsureTrailhead();
        var a = s.AddChildPage(head.Id, "https://a.com");
        var a1 = s.AddChildPage(a.Id, "https://a.com/1");
        var a2 = s.AddChildPage(a1.Id, "https://a.com/2");

        var closed = s.Close(a.Id);
        Assert.Equal(3, closed.Count);
        Assert.Empty(s.GetChildren(head.Id));
        Assert.Null(s.FindOpenPageByUrl("https://a.com/2"));

        var reopened = s.ReopenLastClosed();
        Assert.Equal(a.Id, reopened!.Id);
        Assert.True(s.Get(a2.Id)!.IsOpen);
        Assert.Equal(a2.Id, s.FindOpenPageByUrl("https://a.com/2")!.Id);
    }

    [Fact]
    public void Undo_only_reopens_what_was_closed_together()
    {
        var clock = new ManualClock();
        var s = new TrailStore(_repo, clock);
        var head = s.EnsureTrailhead();
        var a = s.AddChildPage(head.Id, "https://a.com");
        var child = s.AddChildPage(a.Id, "https://a.com/child");
        s.Close(child.Id);
        clock.Advance(TimeSpan.FromSeconds(5));
        s.Close(a.Id);

        s.ReopenLastClosed(); // reopens a, but child was closed earlier on its own
        Assert.True(s.Get(a.Id)!.IsOpen);
        Assert.False(s.Get(child.Id)!.IsOpen);

        s.ReopenLastClosed();
        Assert.True(s.Get(child.Id)!.IsOpen);
    }

    [Fact]
    public void Focus_after_close_prefers_previous_sibling_then_next_then_parent()
    {
        var s = NewStore();
        var head = s.EnsureTrailhead();
        var a = s.AddChildPage(head.Id, "https://a.com");
        var b = s.AddChildPage(head.Id, "https://b.com");
        var c = s.AddChildPage(head.Id, "https://c.com");
        Assert.Equal(a.Id, s.SuggestFocusAfterClose(b.Id)!.Id);
        Assert.Equal(b.Id, s.SuggestFocusAfterClose(a.Id)!.Id);
        var only = s.AddChildPage(c.Id, "https://c.com/only");
        Assert.Equal(c.Id, s.SuggestFocusAfterClose(only.Id)!.Id);
    }

    [Fact]
    public void Move_reorders_and_reparents_and_refuses_cycles()
    {
        var s = NewStore();
        var head = s.EnsureTrailhead();
        var a = s.AddChildPage(head.Id, "https://a.com");
        var b = s.AddChildPage(head.Id, "https://b.com");
        var a1 = s.AddChildPage(a.Id, "https://a.com/1");

        s.Move(b.Id, head.Id, 0);
        Assert.Equal([b.Id, a.Id], s.GetChildren(head.Id).Select(n => n.Id));

        s.Move(a1.Id, b.Id, 0);
        Assert.Equal(b.Id, s.Get(a1.Id)!.ParentId);
        Assert.Throws<InvalidOperationException>(() => s.Move(b.Id, a1.Id, 0));
    }

    [Fact]
    public void Finds_existing_page_by_normalized_url()
    {
        var s = NewStore();
        var head = s.EnsureTrailhead();
        var p = s.AddChildPage(head.Id, "https://www.Example.com/docs/?utm_source=x#top");
        Assert.Equal(p.Id, s.FindOpenPageByUrl("http://example.com/docs")!.Id);
        s.UpdatePage(p.Id, url: "https://example.com/other");
        Assert.Null(s.FindOpenPageByUrl("https://example.com/docs"));
        Assert.Equal(p.Id, s.FindOpenPageByUrl("https://example.com/other")!.Id);
    }

    [Fact]
    public void State_survives_reload_from_repository()
    {
        var s = NewStore();
        var head = s.EnsureTrailhead();
        var a = s.AddChildPage(head.Id, "https://a.com", "A");
        s.AddChildPage(a.Id, "https://a.com/1");
        var closed = s.AddChildPage(head.Id, "https://gone.com");
        s.Close(closed.Id);

        var reloaded = NewStore();
        Assert.Equal(4, reloaded.Count);
        Assert.Equal("A", reloaded.GetChildren(head.Id).Single().Title);
        Assert.Single(reloaded.GetChildren(a.Id));
        Assert.Equal(closed.Id, reloaded.ReopenLastClosed()!.Id);
        // New ids continue after the loaded ones.
        Assert.True(reloaded.AddChildPage(head.Id, "https://new.com").Id > closed.Id);
    }

    [Fact]
    public void Purge_deletes_old_closed_subtrees_only()
    {
        var clock = new ManualClock();
        var s = new TrailStore(_repo, clock);
        var head = s.EnsureTrailhead();
        var old = s.AddChildPage(head.Id, "https://old.com");
        s.AddChildPage(old.Id, "https://old.com/1");
        s.Close(old.Id);
        clock.Advance(TimeSpan.FromDays(40));
        var recent = s.AddChildPage(head.Id, "https://recent.com");
        s.Close(recent.Id);

        Assert.Equal(1, s.PurgeClosedBefore(clock.GetUtcNow() - TimeSpan.FromDays(30)));
        Assert.Null(s.Get(old.Id));
        Assert.NotNull(s.Get(recent.Id));
        Assert.Equal(2, s.Count);
    }

    [Fact]
    public void Raises_changes_after_persisting()
    {
        var s = NewStore();
        var events = new List<TrailChange>();
        s.Changed += (_, e) =>
        {
            events.Add(e);
            Assert.Contains(_repo.LoadAll(), n => n.Id == e.Node.Id);
        };
        var head = s.EnsureTrailhead();
        var a = s.AddChildPage(head.Id, "https://a.com");
        s.UpdatePage(a.Id, title: "A");
        s.Close(a.Id);
        Assert.Equal([TrailChangeKind.Added, TrailChangeKind.Added, TrailChangeKind.Updated, TrailChangeKind.Closed], events.Select(e => e.Kind));
    }
}

internal sealed class ManualClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}
