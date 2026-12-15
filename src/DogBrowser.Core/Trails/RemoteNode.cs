namespace DogBrowser.Core.Trails;

/// <summary>A node as written to the sync file: identified by <see cref="Uid"/>, parent by its Uid.</summary>
public sealed record RemoteNode(
    string Uid,
    string? ParentUid,
    double SortKey,
    NodeKind Kind,
    string Title,
    string? Url,
    string? Emoji,
    string? Note,
    string? FaviconUrl,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ClosedAt,
    DateTimeOffset UpdatedAt);
