using System.Diagnostics;

namespace DogBrowser.Adblock;

/// <summary>
/// Keeps the ad-block engine up to date: loads the compiled engine from disk at
/// startup (no recompiling), downloads the lists every <see cref="RefreshInterval"/>,
/// compiles in the background and swaps the new engine in without a pause.
/// </summary>
public sealed class AdblockService : IDisposable
{
    private const string EngineFile = "engine.dat";
    private const string EngineVersionFile = "engine.version";
    // Bump when the native library changes in a way that breaks serialized engines.
    private const string EngineFormat = "dogblock-0.1/adblock-0.13";

    private readonly string _cacheDir;
    private readonly HttpClient _http;
    private readonly IReadOnlyList<FilterListSource> _lists;
    private readonly bool _ownsHttp;
    private AdblockEngine? _engine;
    private int _refreshing;

    public AdblockService(string cacheDir, IReadOnlyList<FilterListSource>? lists = null, HttpClient? http = null)
    {
        _cacheDir = cacheDir;
        _lists = lists ?? FilterLists.Default;
        _ownsHttp = http is null;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        Directory.CreateDirectory(cacheDir);
    }

    public TimeSpan RefreshInterval { get; init; } = TimeSpan.FromHours(24);

    /// <summary>Master switch. When off, every request is allowed.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The current engine, or null until the first load finishes.</summary>
    public AdblockEngine? Engine => Volatile.Read(ref _engine);

    public DateTimeOffset? LastUpdated { get; private set; }

    /// <summary>How long the last check took, for the &lt;1 ms per request target.</summary>
    public TimeSpan LastCheckDuration { get; private set; }

    public event EventHandler? EngineChanged;
    public event EventHandler<Exception>? UpdateFailed;

    /// <summary>
    /// Loads the cached engine if there is one, then refreshes the lists in the
    /// background when they are older than <see cref="RefreshInterval"/>.
    /// </summary>
    public async Task StartAsync(CancellationToken ct = default)
    {
        try
        {
            await Task.Run(LoadCachedEngine, ct).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // Another window of this profile is writing the files right now: use the lists instead.
        }
        // Turned off: no downloads at all (the privacy notice promises it).
        if (Enabled && (Engine is null || IsStale()))
            await RefreshAsync(ct).ConfigureAwait(false);
    }

    public CheckResult Check(string url, string sourceUrl, string requestType)
    {
        if (!Enabled || Engine is not { } engine)
            return CheckResult.Allowed;
        var start = Stopwatch.GetTimestamp();
        var result = engine.Check(url, sourceUrl, requestType);
        LastCheckDuration = Stopwatch.GetElapsedTime(start);
        return result;
    }

    public CosmeticResources GetCosmeticResources(string pageUrl) =>
        Enabled && Engine is { } e ? e.GetCosmeticResources(pageUrl) : CosmeticResources.Empty;

    public IReadOnlyList<string> GetHiddenClassIdSelectors(IEnumerable<string> classes, IEnumerable<string> ids, IEnumerable<string> exceptions) =>
        Enabled && Engine is { } e ? e.GetHiddenClassIdSelectors(classes, ids, exceptions) : [];

    /// <summary>Downloads every list (falling back to the cached copy), compiles and swaps the engine.</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _refreshing, 1) == 1)
            return;
        try
        {
            var texts = new List<string>();
            var trusted = new List<string>();
            foreach (var list in _lists)
            {
                var text = await DownloadOrCachedAsync(list, ct).ConfigureAwait(false);
                if (text is not null)
                    (list.Trusted ? trusted : texts).Add(text);
            }
            if (texts.Count + trusted.Count == 0)
                throw new InvalidOperationException("No filter list could be downloaded and none is cached.");
            // Older versions downloaded this file every day. It now ships with the app.
            File.Delete(Path.Combine(_cacheDir, ResourcesFile));

            var engine = await Task.Run(() =>
            {
                var e = AdblockEngine.FromRules(texts, trusted);
                LoadResources(e);
                return e;
            }, ct).ConfigureAwait(false);

            await File.WriteAllBytesAsync(Path.Combine(_cacheDir, EngineFile), engine.Serialize(), ct).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(_cacheDir, EngineVersionFile), EngineFormat, ct).ConfigureAwait(false);
            Swap(engine);
            LastUpdated = DateTimeOffset.UtcNow;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            UpdateFailed?.Invoke(this, ex);
        }
        finally
        {
            Volatile.Write(ref _refreshing, 0);
        }
    }

    /// <summary>Uses an engine built elsewhere (tests, or rules typed by the user).</summary>
    public void Swap(AdblockEngine engine)
    {
        var old = Interlocked.Exchange(ref _engine, engine);
        old?.Dispose(); // Safe even if a request is mid-check: the native call holds a reference.
        EngineChanged?.Invoke(this, EventArgs.Empty);
    }

    private void LoadCachedEngine()
    {
        var path = Path.Combine(_cacheDir, EngineFile);
        var versionPath = Path.Combine(_cacheDir, EngineVersionFile);
        if (!File.Exists(path) || !File.Exists(versionPath) || File.ReadAllText(versionPath) != EngineFormat)
            return;
        var engine = AdblockEngine.Deserialize(File.ReadAllBytes(path));
        if (engine is null)
            return;
        LoadResources(engine); // Scriptlet resources are not part of the serialized engine.
        LastUpdated = File.GetLastWriteTimeUtc(path);
        Swap(engine);
    }

    /// <summary>
    /// File name of the scriptlet resources built from uBlock Origin by tools/build-scriptlets.mjs.
    /// Looked for in the cache folder first, then next to the app (<see cref="BundledDir"/>).
    /// Without it, scriptlet filters (such as the ones removing YouTube video ads) are skipped.
    /// </summary>
    public const string ScriptletsFile = "scriptlets.json";

    /// <summary>
    /// File name of Brave's resources. They can run inside pages, so they come only from
    /// the app folder, at the version fixed in the build, and never from a download.
    /// </summary>
    public const string ResourcesFile = "resources.json";

    /// <summary>Folder with files shipped with the app; defaults to the app folder.</summary>
    public string BundledDir { get; init; } = AppContext.BaseDirectory;

    private void LoadResources(AdblockEngine engine)
    {
        var scriptlets = Path.Combine(_cacheDir, ScriptletsFile);
        if (!File.Exists(scriptlets))
            scriptlets = Path.Combine(BundledDir, ScriptletsFile);
        // adblock-rust replaces resources on each call, so merge the JSON arrays first.
        var parts = new[] { Path.Combine(BundledDir, ResourcesFile), scriptlets }
            .Where(File.Exists)
            .Select(f => File.ReadAllText(f).Trim())
            .Where(t => t.StartsWith('[') && t.EndsWith(']') && t.Length > 2)
            .Select(t => t[1..^1])
            .ToList();
        if (parts.Count > 0)
            engine.UseResources("[" + string.Join(',', parts) + "]");
    }

    private bool IsStale() => LastUpdated is not { } t || DateTimeOffset.UtcNow - t > RefreshInterval;

    private async Task<string?> DownloadOrCachedAsync(FilterListSource list, CancellationToken ct)
    {
        var cachePath = Path.Combine(_cacheDir, list.Id + ".txt");
        foreach (var url in new[] { list.Url, list.FallbackUrl })
        {
            if (url is null)
                continue;
            try
            {
                var text = await _http.GetStringAsync(url, ct).ConfigureAwait(false);
                if (text.Length > 0)
                {
                    await File.WriteAllTextAsync(cachePath, text, ct).ConfigureAwait(false);
                    return text;
                }
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { } // timeout
        }
        return File.Exists(cachePath) ? await File.ReadAllTextAsync(cachePath, ct).ConfigureAwait(false) : null;
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _engine, null)?.Dispose();
        if (_ownsHttp)
            _http.Dispose();
    }
}
