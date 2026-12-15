namespace DogBrowser.Core.Navigation;

public enum RouteAction
{
    /// <summary>Let the current page navigate; the node's URL is updated afterwards.</summary>
    StayInPage,
    /// <summary>The address is already open: show that node instead of duplicating it.</summary>
    FocusExisting,
    /// <summary>Create a page under the source page.</summary>
    CreateChild,
    /// <summary>Create a page right after the source page, under the same parent.</summary>
    CreateSibling,
    /// <summary>Create a page at the end of the current trailhead.</summary>
    CreateInTrailhead,
    /// <summary>Open a temporary window outside the tree (login, payment) that keeps window.opener.</summary>
    OpenPopup,
}

/// <param name="Action">What to do.</param>
/// <param name="Url">The URL to load.</param>
/// <param name="NodeId">The existing node for <see cref="RouteAction.FocusExisting"/>; the anchor node for creations.</param>
public sealed record RouteDecision(RouteAction Action, string Url, long? NodeId = null);
