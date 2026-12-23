namespace DogBrowser.Core.Navigation;

/// <param name="Name">Shown in the menu.</param>
/// <param name="Template">Search address, with {0} where the search goes.</param>
public sealed record SearchEngine(string Name, string Template);

/// <summary>The search engines offered in the menu, the same ones as on the Mac. Any other goes in as an address.</summary>
public static class SearchEngines
{
    public static readonly IReadOnlyList<SearchEngine> All =
    [
        new("DuckDuckGo", CommandParser.DefaultSearchTemplate),
        new("Google", "https://www.google.com/search?q={0}"),
        new("Bing", "https://www.bing.com/search?q={0}"),
        new("Ecosia", "https://www.ecosia.org/search?q={0}"),
        new("Kagi", "https://kagi.com/search?q={0}"),
    ];

    /// <summary>
    /// The engine a template belongs to, or null for an address of the user's own. A template that
    /// is not valid searches with the default (see <see cref="CommandParser.ToUrl"/>), so it counts as that one.
    /// </summary>
    public static SearchEngine? Find(string? template) =>
        UrlSafety.IsValidSearchTemplate(template) ? All.FirstOrDefault(e => e.Template == template) : All[0];
}
