using System.ComponentModel;
using System.Runtime.CompilerServices;
using DogBrowser.Core.Persistence;
using Microsoft.UI.Xaml;

namespace DogBrowser.App.ViewModels;

/// <summary>One row of the downloads list.</summary>
public sealed class DownloadItemViewModel : INotifyPropertyChanged
{
    private string _path;
    private long _received;
    private long _total;
    private DownloadState _state;
    private string? _error;

    public DownloadItemViewModel(DownloadRecord r)
    {
        Id = r.Id;
        Url = r.Url;
        _path = r.Path;
        _received = r.ReceivedBytes;
        _total = r.TotalBytes;
        _state = r.State;
        _error = r.Error;
    }

    public long Id { get; }
    public string Url { get; }
    public string Path => _path;
    public string FileName => _path[(_path.LastIndexOfAny(['\\', '/']) + 1)..];
    public DownloadState State => _state;

    public void Update(string path, long received, long total, DownloadState state, string? error)
    {
        _path = path;
        _received = received;
        _total = total;
        _state = state;
        _error = error;
        OnPropertyChanged(null); // every derived property
    }

    public string Status => _state switch
    {
        DownloadState.InProgress => _total > 0 ? $"{Size(_received)} de {Size(_total)}" : Size(_received),
        DownloadState.Paused => $"Pausado · {Size(_received)}" + (_total > 0 ? $" de {Size(_total)}" : ""),
        DownloadState.Completed => $"Concluído · {Size(_total > 0 ? _total : _received)}",
        _ => string.IsNullOrEmpty(_error) ? "Não concluído" : _error,
    };

    public double Progress => _total > 0 ? 100.0 * _received / _total : 0;
    public bool IsIndeterminate => _state == DownloadState.InProgress && _total <= 0;
    public Visibility ProgressVisibility => _state is DownloadState.InProgress or DownloadState.Paused ? Visibility.Visible : Visibility.Collapsed;
    public bool IsPaused => _state == DownloadState.Paused;
    public Visibility PauseVisibility => _state == DownloadState.InProgress ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ResumeVisibility => _state == DownloadState.Paused ? Visibility.Visible : Visibility.Collapsed;
    public Visibility CancelVisibility => _state is DownloadState.InProgress or DownloadState.Paused ? Visibility.Visible : Visibility.Collapsed;
    public Visibility RemoveVisibility => _state is DownloadState.Completed or DownloadState.Interrupted ? Visibility.Visible : Visibility.Collapsed;
    public Visibility FolderVisibility => _state == DownloadState.Completed ? Visibility.Visible : Visibility.Collapsed;
    public double Opacity => _state == DownloadState.Interrupted ? 0.6 : 1;

    public static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0.0} MB",
        _ => $"{bytes / 1024.0 / 1024 / 1024:0.00} GB",
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
