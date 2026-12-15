using System.Text.Json;
using System.Text.Json.Serialization;

namespace DogBrowser.Adblock;

public enum BlockDecision
{
    Allow,
    Block,
    /// <summary>Answer with <see cref="CheckResult.RedirectDataUrl"/> instead of the real resource.</summary>
    Redirect,
}

public readonly record struct CheckResult(BlockDecision Decision, string? RedirectDataUrl = null)
{
    public static readonly CheckResult Allowed = new(BlockDecision.Allow);
    public bool ShouldBlock => Decision != BlockDecision.Allow;
}

/// <summary>Cosmetic filtering for one page: CSS to hide and scriptlets to run.</summary>
public sealed record CosmeticResources(
    [property: JsonPropertyName("hide_selectors")] IReadOnlyList<string> HideSelectors,
    [property: JsonPropertyName("procedural_actions")] IReadOnlyList<string> ProceduralActions,
    [property: JsonPropertyName("exceptions")] IReadOnlyList<string> Exceptions,
    [property: JsonPropertyName("injected_script")] string InjectedScript,
    [property: JsonPropertyName("generichide")] bool GenericHide)
{
    public static readonly CosmeticResources Empty = new([], [], [], "", false);
}

/// <summary>
/// A compiled set of filter lists. Thread-safe: it can be checked from the UI thread
/// while another engine is being compiled in the background.
/// </summary>
public sealed class AdblockEngine : IDisposable
{
    private readonly EngineHandle _handle;

    private AdblockEngine(EngineHandle handle)
    {
        if (handle.IsInvalid)
            throw new InvalidOperationException("The ad-block engine could not be created.");
        _handle = handle;
    }

    /// <summary>
    /// Compiles filter list text (several lists can be joined with newlines). Rules in
    /// <paramref name="trustedRules"/> may also use scriptlets that require trust, as
    /// uBlock Origin allows for its own lists. Can take a while for full lists: call off the UI thread.
    /// </summary>
    public static AdblockEngine FromRules(string rules, string? trustedRules = null) => new(NativeMethods.EngineNew(rules, trustedRules));

    public static AdblockEngine FromRules(IEnumerable<string> lists, IEnumerable<string>? trustedLists = null)
    {
        var trusted = trustedLists?.ToList();
        return FromRules(string.Join('\n', lists), trusted is { Count: > 0 } ? string.Join('\n', trusted) : null);
    }

    /// <summary>Loads an engine saved with <see cref="Serialize"/>. Returns null if the data is stale or corrupt.</summary>
    public static unsafe AdblockEngine? Deserialize(ReadOnlySpan<byte> data)
    {
        fixed (byte* p = data)
        {
            var handle = NativeMethods.EngineDeserialize(p, (nuint)data.Length);
            if (handle.IsInvalid)
            {
                handle.Dispose();
                return null;
            }
            return new AdblockEngine(handle);
        }
    }

    public byte[] Serialize()
    {
        var p = NativeMethods.EngineSerialize(_handle, out var len);
        if (p == IntPtr.Zero)
            return [];
        try
        {
            var bytes = new byte[(int)len];
            System.Runtime.InteropServices.Marshal.Copy(p, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            NativeMethods.BufferFree(p, len);
        }
    }

    /// <summary>Loads scriptlet and redirect resources (Brave's resources.json format).</summary>
    public bool UseResources(string resourcesJson) => NativeMethods.EngineUseResourcesJson(_handle, resourcesJson);

    /// <param name="url">The resource being requested.</param>
    /// <param name="sourceUrl">The page that requested it (decides first- vs third-party).</param>
    /// <param name="requestType">An adblock request type; see <see cref="RequestTypes"/>.</param>
    public CheckResult Check(string url, string sourceUrl, string requestType)
    {
        var code = NativeMethods.EngineCheck(_handle, url, sourceUrl, requestType, out var redirect);
        return code switch
        {
            NativeMethods.Block => new CheckResult(BlockDecision.Block),
            NativeMethods.Redirect => new CheckResult(BlockDecision.Redirect, NativeMethods.TakeString(redirect)),
            _ => CheckResult.Allowed,
        };
    }

    public CosmeticResources GetCosmeticResources(string pageUrl)
    {
        var json = NativeMethods.TakeString(NativeMethods.EngineUrlCosmeticResources(_handle, pageUrl));
        return json is null ? CosmeticResources.Empty
            : JsonSerializer.Deserialize(json, AdblockJson.Default.CosmeticResources) ?? CosmeticResources.Empty;
    }

    /// <summary>Generic hide rules that apply to the given class names and ids found on the page.</summary>
    public IReadOnlyList<string> GetHiddenClassIdSelectors(IEnumerable<string> classes, IEnumerable<string> ids, IEnumerable<string> exceptions)
    {
        var json = NativeMethods.TakeString(NativeMethods.EngineHiddenClassIdSelectors(
            _handle,
            JsonSerializer.Serialize(classes.ToArray(), AdblockJson.Default.StringArray),
            JsonSerializer.Serialize(ids.ToArray(), AdblockJson.Default.StringArray),
            JsonSerializer.Serialize(exceptions.ToArray(), AdblockJson.Default.StringArray)));
        return json is null ? [] : JsonSerializer.Deserialize(json, AdblockJson.Default.StringArray) ?? [];
    }

    public void Dispose() => _handle.Dispose();
}

[JsonSerializable(typeof(CosmeticResources))]
[JsonSerializable(typeof(string[]))]
internal partial class AdblockJson : JsonSerializerContext;
