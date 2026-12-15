namespace DogBrowser.Adblock;

/// <param name="Id">File name in the cache.</param>
/// <param name="Name">Shown in settings and on the About page.</param>
/// <param name="Url">Primary download URL.</param>
/// <param name="FallbackUrl">Mirror used when the primary fails.</param>
/// <param name="License">Shown on the About page, as the list licenses require attribution.</param>
/// <param name="Trusted">The list may use scriptlets that require trust (uBlock Origin's own lists).</param>
public sealed record FilterListSource(string Id, string Name, string Url, string? FallbackUrl, string License, bool Trusted = false);

public static class FilterLists
{
    public static readonly FilterListSource EasyList = new(
        "easylist", "EasyList",
        "https://easylist.to/easylist/easylist.txt",
        "https://raw.githubusercontent.com/easylist/easylist/gh-pages/easylist.txt",
        "GPLv3 ou CC BY-SA 3.0, The EasyList authors");

    public static readonly FilterListSource EasyPrivacy = new(
        "easyprivacy", "EasyPrivacy",
        "https://easylist.to/easylist/easyprivacy.txt",
        "https://raw.githubusercontent.com/easylist/easylist/gh-pages/easyprivacy.txt",
        "GPLv3 ou CC BY-SA 3.0, The EasyList authors");

    /// <summary>uBlock Origin's own filters: the scriptlets that remove YouTube video ads live here.</summary>
    public static readonly FilterListSource UBlockFilters = new(
        "ublock-filters", "uBlock filters",
        "https://ublockorigin.github.io/uAssets/filters/filters.txt",
        "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/filters.txt",
        "GPLv3, uBlock Origin contributors", Trusted: true);

    public static readonly FilterListSource UBlockQuickFixes = new(
        "ublock-quick-fixes", "uBlock filters – Quick fixes",
        "https://ublockorigin.github.io/uAssets/filters/quick-fixes.txt",
        "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/quick-fixes.txt",
        "GPLv3, uBlock Origin contributors", Trusted: true);

    /// <summary>Scriptlet and redirect bodies in adblock-rust's format, maintained by Brave.</summary>
    public static readonly FilterListSource Resources = new(
        "resources.json", "Brave adblock resources",
        "https://raw.githubusercontent.com/brave/adblock-resources/master/dist/resources.json",
        null,
        "MPL-2.0 / GPLv3, Brave Software and uBlock Origin contributors");

    /// <summary>For the About page: scriptlets built from uBlock Origin's sources at build time.</summary>
    public const string ScriptletsCredit = "uBlock Origin scriptlets: GPLv3, Raymond Hill e contribuidores do uBlock Origin";

    public static readonly IReadOnlyList<FilterListSource> Default = [EasyList, EasyPrivacy, UBlockFilters, UBlockQuickFixes];
}
