using System.Collections.ObjectModel;
using System.Diagnostics;
using DogBrowser.App.ViewModels;
using DogBrowser.Core.Persistence;
using Microsoft.Web.WebView2.Core;

namespace DogBrowser.App.Browser;

/// <summary>
/// Dog's own downloads list in place of Edge's download bubble. Files go where WebView2
/// puts them (the Downloads folder); the list is kept in the profile database.
/// </summary>
public sealed class DownloadController
{
    private readonly SqliteStore _db;
    private readonly Dictionary<long, CoreWebView2DownloadOperation> _live = new();
    private readonly Dictionary<long, DateTime> _lastSaved = new();

    public DownloadController(SqliteStore db)
    {
        _db = db;
        _db.MarkUnfinishedDownloadsInterrupted();
        foreach (var r in _db.LoadDownloads())
            Items.Add(new DownloadItemViewModel(r));
    }

    /// <summary>Newest first. Changed on the UI thread (WebView2 raises its events there).</summary>
    public ObservableCollection<DownloadItemViewModel> Items { get; } = new();

    public int ActiveCount => Items.Count(i => i.State is DownloadState.InProgress or DownloadState.Paused);

    /// <summary>A download began: the window shows the list.</summary>
    public event EventHandler<DownloadItemViewModel>? Started;

    /// <summary>Progress, pause, finish... for the footer badge.</summary>
    public event EventHandler? Changed;

    public void Attach(CoreWebView2 core) => core.DownloadStarting += OnDownloadStarting;

    private void OnDownloadStarting(CoreWebView2 sender, CoreWebView2DownloadStartingEventArgs e)
    {
        e.Handled = true; // no Edge download bubble: ours instead
        var op = e.DownloadOperation;
        var total = Total(op);
        var id = _db.AddDownload(op.Uri, e.ResultFilePath, total, DateTimeOffset.UtcNow);
        var item = new DownloadItemViewModel(new DownloadRecord(id, op.Uri, e.ResultFilePath, total, 0, DownloadState.InProgress, DateTimeOffset.UtcNow, null));
        Items.Insert(0, item);
        _live[id] = op;

        op.BytesReceivedChanged += (_, _) => Save(id, item, op, force: false);
        op.StateChanged += (_, _) => Save(id, item, op, force: true);
        Started?.Invoke(this, item);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Save(long id, DownloadItemViewModel item, CoreWebView2DownloadOperation op, bool force)
    {
        var state = op.State switch
        {
            CoreWebView2DownloadState.Completed => DownloadState.Completed,
            CoreWebView2DownloadState.Interrupted => DownloadState.Interrupted,
            _ => op.CanResume && item.IsPaused ? DownloadState.Paused : DownloadState.InProgress,
        };
        string? error = state == DownloadState.Interrupted ? Describe(op.InterruptReason) : null;
        var total = Total(op);
        item.Update(op.ResultFilePath, op.BytesReceived, total, state, error);

        // Progress arrives many times a second: write it at most twice a second.
        var now = DateTime.UtcNow;
        if (force || state != DownloadState.InProgress || !_lastSaved.TryGetValue(id, out var last) || now - last > TimeSpan.FromMilliseconds(500))
        {
            _db.UpdateDownload(id, op.ResultFilePath, op.BytesReceived, total, state, error);
            _lastSaved[id] = now;
        }
        if (state is DownloadState.Completed or DownloadState.Interrupted)
        {
            _live.Remove(id);
            _lastSaved.Remove(id);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Pause(DownloadItemViewModel item)
    {
        if (_live.TryGetValue(item.Id, out var op) && op.State == CoreWebView2DownloadState.InProgress)
        {
            op.Pause();
            item.Update(op.ResultFilePath, op.BytesReceived, Total(op), DownloadState.Paused, null);
            _db.UpdateDownload(item.Id, op.ResultFilePath, op.BytesReceived, Total(op), DownloadState.Paused);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Resume(DownloadItemViewModel item)
    {
        if (_live.TryGetValue(item.Id, out var op) && op.CanResume)
        {
            op.Resume();
            item.Update(op.ResultFilePath, op.BytesReceived, Total(op), DownloadState.InProgress, null);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Cancel(DownloadItemViewModel item)
    {
        if (_live.TryGetValue(item.Id, out var op))
            op.Cancel(); // StateChanged → Interrupted
    }

    /// <summary>Takes the entry off the list. The file stays where it is.</summary>
    public void Remove(DownloadItemViewModel item)
    {
        if (_live.ContainsKey(item.Id))
            return;
        _db.DeleteDownload(item.Id);
        Items.Remove(item);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ClearFinished()
    {
        _db.ClearFinishedDownloads();
        foreach (var done in Items.Where(i => i.State is DownloadState.Completed or DownloadState.Interrupted).ToList())
            Items.Remove(done);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public static bool Open(DownloadItemViewModel item)
    {
        if (item.State != DownloadState.Completed || !File.Exists(item.Path))
            return false;
        Process.Start(new ProcessStartInfo(item.Path) { UseShellExecute = true });
        return true;
    }

    public static void ShowInFolder(DownloadItemViewModel item)
    {
        if (File.Exists(item.Path))
            Process.Start("explorer.exe", $"/select,\"{item.Path}\"");
        else if (Path.GetDirectoryName(item.Path) is { } dir && Directory.Exists(dir))
            Process.Start("explorer.exe", $"\"{dir}\"");
    }

    public static void OpenDownloadsFolder()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (Directory.Exists(dir))
            Process.Start("explorer.exe", $"\"{dir}\"");
    }

    /// <summary>Total size, or 0 when the server did not say.</summary>
    private static long Total(CoreWebView2DownloadOperation op) => Math.Max(op.TotalBytesToReceive, 0L);

    private static string Describe(CoreWebView2DownloadInterruptReason reason) => reason switch
    {
        CoreWebView2DownloadInterruptReason.UserCanceled => "Cancelado",
        CoreWebView2DownloadInterruptReason.NetworkFailed or CoreWebView2DownloadInterruptReason.NetworkTimeout
            or CoreWebView2DownloadInterruptReason.NetworkDisconnected => "Falhou: problema de rede",
        CoreWebView2DownloadInterruptReason.FileNoSpace => "Falhou: disco cheio",
        CoreWebView2DownloadInterruptReason.FileAccessDenied => "Falhou: sem permissão na pasta",
        CoreWebView2DownloadInterruptReason.FileBlockedByPolicy or CoreWebView2DownloadInterruptReason.FileSecurityCheckFailed
            or CoreWebView2DownloadInterruptReason.FileMalicious => "Bloqueado pelo Windows (segurança)",
        CoreWebView2DownloadInterruptReason.UserShutdown => "O Dog foi fechado durante o download.",
        _ => $"Falhou ({reason})",
    };
}
