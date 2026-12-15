namespace DogBrowser.Core.Trails;

public enum TrailChangeKind
{
    Added,
    Updated,
    Moved,
    Closed,
    Reopened,
    Deleted,
}

/// <summary>Raised by <see cref="TrailStore"/> after every change, already persisted.</summary>
public sealed record TrailChange(TrailChangeKind Kind, TrailNode Node, long? OldParentId = null);
