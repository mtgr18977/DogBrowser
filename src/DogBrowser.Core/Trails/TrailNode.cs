namespace DogBrowser.Core.Trails;

/// <summary>What a node in the Farejadas tree represents.</summary>
public enum NodeKind
{
    /// <summary>A web page. Has a URL.</summary>
    Page = 0,
    /// <summary>The root of a project: a named starting point that holds pages.</summary>
    Trailhead = 1,
    /// <summary>A folder that groups trailheads or pages. Has no URL.</summary>
    Folder = 2,
}

/// <summary>
/// One node of the tree. The tree is the only navigation model: there are no tabs,
/// and history is the shape of the tree itself.
/// </summary>
public sealed class TrailNode
{
    public long Id { get; internal set; }

    /// <summary>Stable identity across computers (local <see cref="Id"/>s differ per device).</summary>
    public string Uid { get; internal set; } = "";

    /// <summary>When a synced field last changed (title, URL, place in the tree, closed state...).</summary>
    public DateTimeOffset UpdatedAt { get; internal set; }
    public long? ParentId { get; internal set; }

    /// <summary>Order among siblings. Fractional so a move only rewrites one row.</summary>
    public double SortKey { get; internal set; }

    public NodeKind Kind { get; internal set; }
    public string Title { get; internal set; } = "";
    public string? Url { get; internal set; }
    public string? FaviconUrl { get; internal set; }
    public string? Emoji { get; internal set; }
    public string? Note { get; internal set; }
    public DateTimeOffset CreatedAt { get; internal set; }
    public DateTimeOffset? LastVisitedAt { get; internal set; }

    /// <summary>Set when the node (or an ancestor) was closed. Cleared by undo.</summary>
    public DateTimeOffset? ClosedAt { get; internal set; }

    /// <summary>Scroll position saved when the page's web view is recycled.</summary>
    public double ScrollY { get; internal set; }

    public bool IsOpen => ClosedAt is null;

    /// <summary>The label shown in the sidebar: emoji, title, or URL as a fallback.</summary>
    public string DisplayTitle
    {
        get
        {
            var text = !string.IsNullOrWhiteSpace(Title) ? Title : Url ?? "";
            return string.IsNullOrEmpty(Emoji) ? text : $"{Emoji} {text}";
        }
    }

    public TrailNode Clone() => (TrailNode)MemberwiseClone();
}
