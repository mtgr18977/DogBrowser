using DogBrowser.Core.Sites;
using DogBrowser.Core.Trails;

namespace DogBrowser.Core.Navigation;

/// <summary>
/// Decides where each navigation goes in the tree. Pure: it reads the store and
/// the site rules but never changes them; <see cref="Apply"/> does that.
/// </summary>
/// <remarks>
/// Rules, in order:
/// 1. A new window with a size/position, or a blank one the opener will drive (OAuth, payment), is a popup outside the tree.
/// 2. An address that is already open focuses that node, unless Alt asks for a duplicate.
/// 3. A typed address becomes a new page at the end of the current trailhead.
/// 4. Any other link or new window becomes a child of the source page (Shift: a sibling, i.e. a side trail).
/// In-page navigations (redirects, form posts, SPA route changes, links on links-in-place
/// sites) never reach the router: the page script lets them through and the page node just
/// follows its web view. That keeps logins and web apps working.
/// </remarks>
public sealed class NavigationRouter(TrailStore store, SiteRuleSet rules)
{
    public RouteDecision Decide(NavigationRequest req)
    {
        var source = req.SourceNodeId is { } sid ? store.Get(sid) : null;
        var url = req.TargetUrl?.Trim() ?? "";
        var isBlank = url.Length == 0 || url.StartsWith("about:blank", StringComparison.OrdinalIgnoreCase);

        if (req.Origin == NavigationOrigin.NewWindow)
        {
            var policy = rules.For(source?.Url).PopupPolicy;
            var popup = policy switch
            {
                PopupPolicy.AlwaysPopup => true,
                PopupPolicy.AlwaysPage => isBlank, // a blank window still needs its opener
                _ => req.HasWindowFeatures || isBlank,
            };
            if (popup)
                return new RouteDecision(RouteAction.OpenPopup, url, source?.Id);
        }

        if (source is not null && req.Origin == NavigationOrigin.LinkClick && UrlNormalizer.AreSamePage(source.Url, url)
            && !req.Modifiers.HasFlag(LinkModifiers.Alt))
            return new RouteDecision(RouteAction.StayInPage, url, source.Id);

        if (!req.Modifiers.HasFlag(LinkModifiers.Alt) && store.FindOpenPageByUrl(url, excludeId: source?.Id) is { } existing)
            return new RouteDecision(RouteAction.FocusExisting, url, existing.Id);

        if (req.Origin == NavigationOrigin.Typed || source is null)
        {
            var trailhead = req.CurrentTrailheadId ?? (source is null ? null : store.GetTrailheadOf(source.Id)?.Id);
            return new RouteDecision(RouteAction.CreateInTrailhead, url, trailhead);
        }

        // A trailhead or folder has no siblings to be "beside" in the sense of a side trail.
        if (req.Modifiers.HasFlag(LinkModifiers.Shift) && source.Kind == NodeKind.Page)
            return new RouteDecision(RouteAction.CreateSibling, url, source.Id);

        return new RouteDecision(RouteAction.CreateChild, url, source.Id);
    }

    /// <summary>
    /// Applies a decision to the store. Returns the node to show, or null for
    /// <see cref="RouteAction.StayInPage"/> and <see cref="RouteAction.OpenPopup"/>.
    /// </summary>
    public TrailNode? Apply(RouteDecision decision)
    {
        switch (decision.Action)
        {
            case RouteAction.FocusExisting:
                return store.Get(decision.NodeId!.Value);
            case RouteAction.CreateChild:
                return store.AddChildPage(decision.NodeId!.Value, decision.Url);
            case RouteAction.CreateSibling:
                return store.AddSiblingPage(decision.NodeId!.Value, decision.Url);
            case RouteAction.CreateInTrailhead:
                var parent = decision.NodeId is { } t && store.Get(t) is { IsOpen: true } ? t : store.EnsureTrailhead().Id;
                return store.AddChildPage(parent, decision.Url);
            default:
                return null;
        }
    }

    public TrailNode? Route(NavigationRequest req) => Apply(Decide(req));
}
