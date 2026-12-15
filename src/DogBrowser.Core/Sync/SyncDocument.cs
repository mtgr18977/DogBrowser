using System.Text.Json;
using System.Text.Json.Serialization;
using DogBrowser.Core.Persistence;
using DogBrowser.Core.Sites;
using DogBrowser.Core.Trails;

namespace DogBrowser.Core.Sync;

/// <summary>
/// What one computer writes to the shared folder: its whole tree (closed pages included),
/// deletions, the site rules the user changed and the synced settings. Each computer writes
/// only its own file and reads everyone else's, so the cloud never sees two writers on one file.
/// </summary>
public sealed record SyncDocument
{
    public const string CurrentFormat = "dogbrowser-sync/1";

    public string Format { get; init; } = CurrentFormat;
    public required string DeviceId { get; init; }
    public string DeviceName { get; init; } = "";
    public DateTimeOffset WrittenAt { get; init; }
    public IReadOnlyList<RemoteNode> Nodes { get; init; } = [];
    public IReadOnlyList<Tombstone> Tombstones { get; init; } = [];
    public IReadOnlyList<SyncSiteRule> SiteRules { get; init; } = [];
    public IReadOnlyList<SyncedSetting> Settings { get; init; } = [];

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Parses a sync file. Returns null if it is not one, or from a newer, unknown format.</summary>
    public static SyncDocument? Parse(string json)
    {
        try
        {
            var doc = JsonSerializer.Deserialize<SyncDocument>(json, Json);
            return doc is { Format: CurrentFormat } && !string.IsNullOrEmpty(doc.DeviceId) ? doc : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>A site rule in the sync file.</summary>
public sealed record SyncSiteRule(string Domain, bool LinksInPlace, bool AdblockPaused, PopupPolicy PopupPolicy, DateTimeOffset UpdatedAt)
{
    public static SyncSiteRule From(SiteRule r) => new(r.Domain, r.LinksInPlace, r.AdblockPaused, r.PopupPolicy, r.UpdatedAt);
    public SiteRule ToRule() => new(Domain, LinksInPlace, AdblockPaused, PopupPolicy) { UpdatedAt = UpdatedAt };
}
