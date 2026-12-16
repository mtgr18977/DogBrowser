using DogBrowser.Core.Trails;

namespace DogBrowser.App.ViewModels;

/// <summary>One row of the Farejadas search results.</summary>
public sealed class SearchResultViewModel(TrailSearchResult result)
{
    public long Id { get; } = result.Node.Id;
    public bool IsClosed { get; } = result.IsClosed;
    public string Title { get; } = result.Node.DisplayTitle;

    /// <summary>Where it is in the tree ("Farejada › Página"), or the address, and whether it is closed.</summary>
    public string Detail { get; } = string.Join("  ·  ", new[]
    {
        result.Path.Count > 0 ? string.Join(" › ", result.Path) : null,
        result.Node.Kind == NodeKind.Page && result.Path.Count == 0 ? result.Node.Url : null,
        result.IsClosed ? "fechada" : null,
    }.Where(s => !string.IsNullOrEmpty(s)));

    public double Opacity => IsClosed ? 0.6 : 1;
}
