using DogBrowser.Core.Navigation;
using DogBrowser.Core.Persistence;
using DogBrowser.Core.Sites;
using DogBrowser.Core.Trails;

namespace DogBrowser.Core.Tests;

public class NavigationTests
{
    private readonly TrailStore _store = new(new InMemoryTrailRepository());
    private readonly SiteRuleSet _rules = new();
    private NavigationRouter Router => new(_store, _rules);

    [Fact]
    public void Link_click_creates_child_of_source()
    {
        var head = _store.EnsureTrailhead();
        var page = _store.AddChildPage(head.Id, "https://news.example.com");
        var node = Router.Route(new NavigationRequest("https://story.example.org/1", page.Id, NavigationOrigin.LinkClick));
        Assert.Equal(page.Id, node!.ParentId);
    }

    [Fact]
    public void Shift_click_creates_side_trail()
    {
        var head = _store.EnsureTrailhead();
        var page = _store.AddChildPage(head.Id, "https://news.example.com");
        var d = Router.Decide(new NavigationRequest("https://story.example.org/1", page.Id, NavigationOrigin.LinkClick, LinkModifiers.Shift));
        Assert.Equal(RouteAction.CreateSibling, d.Action);
        Assert.Equal(head.Id, Router.Apply(d)!.ParentId);
    }

    [Fact]
    public void Already_open_address_is_focused_not_duplicated_unless_alt()
    {
        var head = _store.EnsureTrailhead();
        var a = _store.AddChildPage(head.Id, "https://a.com");
        var b = _store.AddChildPage(head.Id, "https://b.com/page");
        var d = Router.Decide(new NavigationRequest("https://www.b.com/page/#x", a.Id, NavigationOrigin.LinkClick));
        Assert.Equal(new RouteDecision(RouteAction.FocusExisting, "https://www.b.com/page/#x", b.Id), d);

        var dup = Router.Decide(new NavigationRequest("https://b.com/page", a.Id, NavigationOrigin.LinkClick, LinkModifiers.Alt));
        Assert.Equal(RouteAction.CreateChild, dup.Action);
    }

    [Fact]
    public void Clicking_link_to_the_same_page_stays_in_page()
    {
        var head = _store.EnsureTrailhead();
        var a = _store.AddChildPage(head.Id, "https://a.com/x");
        Assert.Equal(RouteAction.StayInPage, Router.Decide(new NavigationRequest("https://a.com/x#section", a.Id, NavigationOrigin.LinkClick)).Action);
    }

    [Theory]
    [InlineData("https://accounts.google.com/o/oauth2/auth?x=1", true, RouteAction.OpenPopup)]
    [InlineData("about:blank", false, RouteAction.OpenPopup)]
    [InlineData("", false, RouteAction.OpenPopup)]
    [InlineData("https://docs.example.com/help", false, RouteAction.CreateChild)]
    public void New_windows_split_into_popups_and_pages(string url, bool features, RouteAction expected)
    {
        var head = _store.EnsureTrailhead();
        var app = _store.AddChildPage(head.Id, "https://claude.ai/new");
        var d = Router.Decide(new NavigationRequest(url, app.Id, NavigationOrigin.NewWindow, HasWindowFeatures: features));
        Assert.Equal(expected, d.Action);
    }

    [Fact]
    public void Popup_policy_always_page_still_keeps_blank_windows_as_popups()
    {
        _rules.Set(new SiteRule("example.com", PopupPolicy: PopupPolicy.AlwaysPage));
        var head = _store.EnsureTrailhead();
        var p = _store.AddChildPage(head.Id, "https://example.com");
        Assert.Equal(RouteAction.CreateChild, Router.Decide(new NavigationRequest("https://x.com", p.Id, NavigationOrigin.NewWindow, HasWindowFeatures: true)).Action);
        Assert.Equal(RouteAction.OpenPopup, Router.Decide(new NavigationRequest("about:blank", p.Id, NavigationOrigin.NewWindow)).Action);
    }

    [Fact]
    public void Typed_address_goes_to_end_of_current_trailhead()
    {
        var head = _store.EnsureTrailhead();
        var other = _store.CreateTrailhead("Trabalho");
        _store.AddChildPage(other.Id, "https://a.com");
        var node = Router.Route(new NavigationRequest("https://typed.com", null, NavigationOrigin.Typed, CurrentTrailheadId: other.Id));
        Assert.Equal(other.Id, node!.ParentId);
        Assert.Equal(node.Id, _store.GetChildren(other.Id)[^1].Id);
        Assert.Empty(_store.GetChildren(head.Id));
    }

    [Fact]
    public void Typed_address_without_trailhead_creates_default_one()
    {
        var node = Router.Route(new NavigationRequest("https://typed.com", null, NavigationOrigin.Typed));
        Assert.Equal(TrailStore.DefaultTrailheadTitle, _store.Get(node!.ParentId!.Value)!.Title);
    }

    [Theory]
    [InlineData("https://mail.google.com/mail/u/0/#inbox", true)]
    [InlineData("https://www.youtube.com/watch?v=x", true)]
    [InlineData("https://m.youtube.com/", true)]
    [InlineData("https://app.fastmail.com/mail/Inbox", true)]
    [InlineData("https://claude.ai/chat/1", true)]
    [InlineData("https://google.com/search?q=x", false)]
    [InlineData("https://news.ycombinator.com", false)]
    public void Default_web_apps_keep_links_in_place(string url, bool inPlace)
    {
        Assert.Equal(inPlace, _rules.For(url).LinksInPlace);
    }

    [Fact]
    public void User_rule_overrides_default_and_is_most_specific()
    {
        var rules = new SiteRuleSet([new SiteRule("youtube.com", LinksInPlace: false), new SiteRule("music.youtube.com", LinksInPlace: true)]);
        Assert.False(rules.For("https://www.youtube.com/").LinksInPlace);
        Assert.True(rules.For("https://music.youtube.com/").LinksInPlace);
    }

    [Theory]
    [InlineData("https://Example.com/A/?b=2&utm_source=x#frag", "example.com/A?b=2")]
    [InlineData("http://www.example.com/", "example.com/")]
    [InlineData("https://example.com:8443/x", "example.com:8443/x")]
    [InlineData("https://youtu.be/abc?si=tracking", "youtu.be/abc")]
    [InlineData("mailto:a@b.com", null)]
    [InlineData("not a url", null)]
    public void Normalizes_urls(string input, string? expected) => Assert.Equal(expected, UrlNormalizer.Normalize(input));

    [Theory]
    [InlineData("example.com", "https://example.com")]
    [InlineData("sub.example.co.uk/path?q=1", "https://sub.example.co.uk/path?q=1")]
    [InlineData("localhost:3000", "http://localhost:3000")]
    [InlineData("192.168.0.1:8080", "https://192.168.0.1:8080")]
    [InlineData("https://claude.ai", "https://claude.ai/")]
    [InlineData("como fazer pão", "https://duckduckgo.com/?q=como%20fazer%20p%C3%A3o")]
    [InlineData("dotnet", "https://duckduckgo.com/?q=dotnet")]
    public void Command_box_parses_addresses_and_searches(string input, string expected) =>
        Assert.Equal(expected, CommandParser.ToUrl(input));

    [Fact]
    public void Every_search_engine_in_the_menu_searches()
    {
        Assert.Equal(CommandParser.DefaultSearchTemplate, SearchEngines.All[0].Template);
        foreach (var engine in SearchEngines.All)
        {
            Assert.EndsWith("q=p%C3%A3o%20caseiro", CommandParser.ToUrl("pão caseiro", engine.Template));
            Assert.Equal(engine, SearchEngines.Find(engine.Template));
        }
    }

    [Theory]
    [InlineData("https://search.example.com/?q={0}", null)] // the user's own address
    [InlineData("javascript:alert('{0}')", "DuckDuckGo")] // not valid: the command box uses the default
    [InlineData(null, "DuckDuckGo")]
    public void The_menu_marks_the_engine_in_use(string? template, string? expected) =>
        Assert.Equal(expected, SearchEngines.Find(template)?.Name);

    [Fact]
    public void Lru_pool_evicts_oldest_but_not_pinned_or_current()
    {
        var pool = new LruPool<int>(3);
        pool.Touch(1); pool.Touch(2); pool.Touch(3);
        pool.SetPinned(1, true);
        Assert.Equal([2], pool.Touch(4));
        Assert.Equal([3], pool.Touch(5));
        Assert.Equal([5, 4, 1], pool.Keys);
        Assert.Empty(pool.Touch(4));
    }
}
