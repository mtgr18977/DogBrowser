namespace DogBrowser.Core.Sites;

/// <summary>How a new window opened by a page is treated.</summary>
public enum PopupPolicy
{
    /// <summary>Sized windows and windows the opener needs (OAuth, payment) become popups; others become pages.</summary>
    Auto = 0,
    /// <summary>Every new window becomes a page in the tree.</summary>
    AlwaysPage = 1,
    /// <summary>Every new window opens as a temporary popup.</summary>
    AlwaysPopup = 2,
}

/// <summary>Per-site behavior. Matches the domain and all its subdomains.</summary>
public sealed record SiteRule(
    string Domain,
    bool LinksInPlace = false,
    bool AdblockPaused = false,
    PopupPolicy PopupPolicy = PopupPolicy.Auto)
{
    /// <summary>When the user last changed this rule (default for built-in rules). Used by sync.</summary>
    public DateTimeOffset UpdatedAt { get; init; }
}
