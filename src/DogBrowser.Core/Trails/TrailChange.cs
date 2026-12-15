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

/// <summary>A tombstone: a node deleted for good, so other computers delete it too.</summary>
public sealed record Tombstone(string Uid, DateTimeOffset DeletedAt);

/// <summary>Raised by <see cref="TrailStore"/> after every change, already persisted.</summary>
public sealed record TrailChange(TrailChangeKind Kind, TrailNode Node, long? OldParentId = null);
