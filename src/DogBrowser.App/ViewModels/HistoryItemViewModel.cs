using DogBrowser.Core.Persistence;

namespace DogBrowser.App.ViewModels;

/// <summary>One visit in the history list.</summary>
public sealed class HistoryItemViewModel(HistoryEntry entry)
{
    public long Id { get; } = entry.Id;
    public string Url { get; } = entry.Url;
    public string Title { get; } = entry.DisplayTitle;

    /// <summary>"14:32 · youtube.com"</summary>
    public string Detail { get; } = $"{entry.VisitedAt.ToLocalTime():HH:mm} · {Host(entry.Url)}";

    private static string Host(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host.StartsWith("www.", StringComparison.Ordinal) ? u.Host[4..] : u.Host : url;
}

/// <summary>A day of history, for the grouped list ("Hoje", "Ontem"...).</summary>
public sealed class HistoryGroup(string key, IEnumerable<HistoryItemViewModel> items) : List<HistoryItemViewModel>(items)
{
    public string Key { get; } = key;
}
