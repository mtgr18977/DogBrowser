using DogBrowser.Core.Sync;
using Microsoft.UI.Dispatching;

namespace DogBrowser.App.Browser;

/// <summary>
/// Runs <see cref="FolderSync"/> for the window: pulls at start, when another computer's
/// file changes and every few minutes; pushes a few seconds after local changes.
/// All sync work happens on the UI thread, because the tree store is single-threaded.
/// </summary>
public sealed class SyncController : IDisposable
{
    private readonly BrowserServices _s;
    private readonly DispatcherQueue _ui;
    private readonly DispatcherQueueTimer _pushTimer;
    private readonly DispatcherQueueTimer _pullTimer;
    private readonly DispatcherQueueTimer _periodicTimer;
    private FileSystemWatcher? _watcher;
    private bool _applying;

    public SyncController(BrowserServices services, DispatcherQueue ui)
    {
        _s = services;
        _ui = ui;
        _pushTimer = NewTimer(TimeSpan.FromSeconds(3), Push);
        _pullTimer = NewTimer(TimeSpan.FromSeconds(2), () => Pull());
        _periodicTimer = NewTimer(TimeSpan.FromMinutes(5), () => { Pull(); Push(); }, repeating: true);

        _s.Trails.Changed += (_, _) => SchedulePush();
        _s.Sites.Changed += (_, _) => SchedulePush();
    }

    public FolderSync? Sync { get; private set; }

    public string? LastError { get; private set; }

    /// <summary>Raised after a pull or push, for the status line.</summary>
    public event EventHandler? StatusChanged;

    /// <summary>Raised when another computer changed a synced setting.</summary>
    public event EventHandler<DogBrowser.Core.Persistence.SyncedSetting>? SettingChanged;

    /// <summary>Starts syncing with the saved folder, if any.</summary>
    public void Start()
    {
        if (_s.SyncFolder is { } folder)
            Enable(folder);
    }

    public void Enable(string folder)
    {
        Disable();
        _s.SyncFolder = folder;
        Sync = new FolderSync(folder, _s.DeviceId, Environment.MachineName, _s.Trails, _s.Sites, _s.Db);
        Sync.SettingChanged += (_, setting) => SettingChanged?.Invoke(this, setting);
        try
        {
            Directory.CreateDirectory(folder);
            _watcher = new FileSystemWatcher(folder, FolderSync.FilePrefix + "*" + FolderSync.FileExtension)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            };
            FileSystemEventHandler onFile = (_, e) =>
            {
                if (Sync?.IsOtherDeviceFile(e.FullPath) == true)
                    _ui.TryEnqueue(() => { _pullTimer.Stop(); _pullTimer.Start(); });
            };
            _watcher.Changed += onFile;
            _watcher.Created += onFile;
            _watcher.Renamed += (s, e) => onFile(s, e);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            LastError = ex.Message;
        }
        Pull();
        Push();
        _periodicTimer.Start();
    }

    public void Disable()
    {
        _periodicTimer.Stop();
        _pushTimer.Stop();
        _pullTimer.Stop();
        _watcher?.Dispose();
        _watcher = null;
        Sync = null;
        _s.SyncFolder = null;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    public SyncResult? Pull()
    {
        if (Sync is null)
            return null;
        try
        {
            _applying = true;
            var result = Sync.Pull();
            LastError = null;
            if (result.ChangedAnything)
            {
                // Pass the merged tree on, so a third computer gets it even if this one goes idle.
                _pushTimer.Stop();
                _pushTimer.Start();
            }
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastError = ex.Message;
            return null;
        }
        finally
        {
            _applying = false;
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Push()
    {
        if (Sync is null)
            return;
        try
        {
            Sync.Push();
            LastError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastError = ex.Message;
            SchedulePush(); // the cloud client may hold the file; try again shortly
        }
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SchedulePush()
    {
        if (Sync is null || _applying)
            return;
        _pushTimer.Stop();
        _pushTimer.Start();
    }

    private DispatcherQueueTimer NewTimer(TimeSpan interval, Action tick, bool repeating = false)
    {
        var t = _ui.CreateTimer();
        t.Interval = interval;
        t.IsRepeating = repeating;
        t.Tick += (_, _) => tick();
        return t;
    }

    public void Dispose()
    {
        if (Sync is not null)
            Push();
        _watcher?.Dispose();
    }
}
