namespace DogBrowser.Core.Navigation;

/// <summary>Where a navigation came from.</summary>
public enum NavigationOrigin
{
    /// <summary>The page script reported a click on a link (left or middle click), before the page navigated.</summary>
    LinkClick,
    /// <summary>The page asked for a new window: target=_blank, window.open, or middle click handled by the engine.</summary>
    NewWindow,
    /// <summary>The user typed an address or a search in the command box.</summary>
    Typed,
}

/// <summary>Modifier keys held during the click.</summary>
[Flags]
public enum LinkModifiers
{
    None = 0,
    /// <summary>Shift: open as a sibling (side trail) instead of a child.</summary>
    Shift = 1,
    /// <summary>Ctrl or middle click: open as a new page even on links-in-place sites.</summary>
    Ctrl = 2,
    /// <summary>Alt: open a duplicate even if the address is already open.</summary>
    Alt = 4,
}

/// <param name="TargetUrl">The URL being opened.</param>
/// <param name="SourceNodeId">The page the navigation started from, if any.</param>
/// <param name="Origin">How it started.</param>
/// <param name="Modifiers">Keys held by the user.</param>
/// <param name="HasWindowFeatures">window.open was called with a size or position (typical of OAuth and payment popups).</param>
/// <param name="CurrentTrailheadId">The trailhead shown in the window, for typed addresses.</param>
public sealed record NavigationRequest(
    string TargetUrl,
    long? SourceNodeId,
    NavigationOrigin Origin,
    LinkModifiers Modifiers = LinkModifiers.None,
    bool HasWindowFeatures = false,
    long? CurrentTrailheadId = null);
