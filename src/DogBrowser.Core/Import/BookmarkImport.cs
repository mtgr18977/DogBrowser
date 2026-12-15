using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using DogBrowser.Core.Trails;

namespace DogBrowser.Core.Import;

/// <summary>A bookmark or a bookmark folder, independent of the browser it came from.</summary>
public sealed record Bookmark(string Title, string? Url, IReadOnlyList<Bookmark> Children)
{
    public bool IsFolder => Url is null;

    public int CountLinks() => IsFolder ? Children.Sum(c => c.CountLinks()) : 1;
}

/// <summary>A browser profile on this computer that has a bookmarks file.</summary>
public sealed record BookmarkSource(string Browser, string Profile, string BookmarksPath)
{
    public string DisplayName => $"{Browser} ({Profile})";
}

/// <summary>
/// Reads bookmarks from Chromium browsers (Chrome, Edge, Brave) and from the HTML file that
/// every browser exports, and copies them into the Farejadas tree.
/// </summary>
public static partial class BookmarkImport
{
    private static readonly (string Browser, string UserData)[] KnownBrowsers =
    [
        ("Google Chrome", @"Google\Chrome\User Data"),
        ("Microsoft Edge", @"Microsoft\Edge\User Data"),
        ("Brave", @"BraveSoftware\Brave-Browser\User Data"),
        ("Vivaldi", @"Vivaldi\User Data"),
    ];

    /// <summary>
    /// Finds the profiles of Chromium browsers installed for this user. <paramref name="localAppData"/>
    /// is %LOCALAPPDATA%; tests pass a temporary folder.
    /// </summary>
    public static IReadOnlyList<BookmarkSource> FindSources(string? localAppData = null)
    {
        localAppData ??= Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var found = new List<BookmarkSource>();
        foreach (var (browser, userData) in KnownBrowsers)
        {
            var root = Path.Combine(localAppData, userData.Replace('\\', Path.DirectorySeparatorChar));
            if (!Directory.Exists(root))
                continue;
            var names = ReadProfileNames(Path.Combine(root, "Local State"));
            var dirs = Directory.EnumerateDirectories(root)
                .Select(Path.GetFileName)
                .Where(d => d is not null && (d == "Default" || d.StartsWith("Profile ", StringComparison.Ordinal)))
                .OrderBy(d => d == "Default" ? "" : d, StringComparer.Ordinal);
            foreach (var dir in dirs)
            {
                var file = Path.Combine(root, dir!, "Bookmarks");
                if (File.Exists(file))
                    found.Add(new BookmarkSource(browser, names.GetValueOrDefault(dir!) ?? dir!, file));
            }
        }
        return found;
    }

    private static Dictionary<string, string> ReadProfileNames(string localStatePath)
    {
        var names = new Dictionary<string, string>();
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(localStatePath));
            if (doc.RootElement.TryGetProperty("profile", out var profile) &&
                profile.TryGetProperty("info_cache", out var cache))
            {
                foreach (var p in cache.EnumerateObject())
                {
                    if (p.Value.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } n)
                        names[p.Name] = n;
                }
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // No Local State: fall back to folder names.
        }
        return names;
    }

    /// <summary>Parses a Chromium "Bookmarks" JSON file into its top-level folders (bar, other, mobile).</summary>
    public static IReadOnlyList<Bookmark> ParseChromium(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var roots = doc.RootElement.GetProperty("roots");
        var result = new List<Bookmark>();
        foreach (var (key, title) in new[] { ("bookmark_bar", "Barra de favoritos"), ("other", "Outros favoritos"), ("synced", "Favoritos do celular") })
        {
            if (roots.TryGetProperty(key, out var node) && node.ValueKind == JsonValueKind.Object)
            {
                var folder = ReadChromiumNode(node) with { Title = title };
                if (folder.Children.Count > 0)
                    result.Add(folder);
            }
        }
        return result;
    }

    private static Bookmark ReadChromiumNode(JsonElement node)
    {
        var title = node.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
        var type = node.TryGetProperty("type", out var t) ? t.GetString() : "folder";
        if (type == "url")
            return new Bookmark(title, node.GetProperty("url").GetString() ?? "", []);
        var children = new List<Bookmark>();
        if (node.TryGetProperty("children", out var kids))
        {
            foreach (var kid in kids.EnumerateArray())
            {
                var b = ReadChromiumNode(kid);
                if (b.IsFolder ? b.Children.Count > 0 : IsImportableUrl(b.Url!))
                    children.Add(b);
            }
        }
        return new Bookmark(title, null, children);
    }

    /// <summary>
    /// Parses the Netscape bookmark HTML that Chrome, Edge, Firefox and Safari export
    /// ("Exportar favoritos"). Returns the top-level items.
    /// </summary>
    public static IReadOnlyList<Bookmark> ParseHtml(string html)
    {
        var root = new List<Bookmark>();
        var stack = new Stack<(string Title, List<Bookmark> Items)>();
        var current = root;
        string? pendingFolder = null;
        foreach (Match m in HtmlToken().Matches(html))
        {
            if (m.Groups["folder"].Success)
            {
                pendingFolder = Decode(m.Groups["folder"].Value);
            }
            else if (m.Groups["href"].Success)
            {
                var url = WebUtility.HtmlDecode(m.Groups["href"].Value);
                if (IsImportableUrl(url))
                    current.Add(new Bookmark(Decode(m.Groups["title"].Value), url, []));
            }
            else if (m.Groups["open"].Success)
            {
                stack.Push((pendingFolder ?? "", current));
                current = [];
                pendingFolder = null;
            }
            else if (m.Groups["close"].Success && stack.Count > 0)
            {
                var (title, parentItems) = stack.Pop();
                if (current.Count > 0)
                {
                    // The outermost <DL> is the file itself, not a folder.
                    if (stack.Count == 0 && title.Length == 0)
                        parentItems.AddRange(current);
                    else
                        parentItems.Add(new Bookmark(title, null, current));
                }
                current = parentItems;
            }
        }
        return root;
    }

    /// <summary>Reads a file that is either a Chromium Bookmarks JSON file or an exported HTML file.</summary>
    public static IReadOnlyList<Bookmark> ParseFile(string path)
    {
        // The browser may have the file open: share it instead of failing.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd();
        return text.TrimStart().StartsWith('{') ? ParseChromium(text) : ParseHtml(text);
    }

    /// <summary>
    /// Copies the bookmarks into a new trailhead named <paramref name="title"/>. Folders become folders,
    /// links become pages. Returns the trailhead, or null when there was nothing to import.
    /// </summary>
    public static TrailNode? Import(TrailStore store, IReadOnlyList<Bookmark> bookmarks, string title)
    {
        if (bookmarks.Sum(b => b.CountLinks()) == 0)
            return null;
        var head = store.CreateTrailhead(title);
        // A single top-level folder (e.g. only the bookmarks bar) needs no extra level.
        var top = bookmarks.Count == 1 && bookmarks[0].IsFolder ? bookmarks[0].Children : bookmarks;
        AddAll(store, head.Id, top);
        return head;
    }

    private static void AddAll(TrailStore store, long parentId, IReadOnlyList<Bookmark> items)
    {
        foreach (var b in items)
        {
            if (b.IsFolder)
            {
                if (b.CountLinks() == 0)
                    continue;
                var folder = store.CreateFolder(b.Title.Length > 0 ? b.Title : "Pasta", parentId);
                AddAll(store, folder.Id, b.Children);
            }
            else
            {
                store.AddChildPage(parentId, b.Url!, b.Title.Length > 0 ? b.Title : null);
            }
        }
    }

    private static bool IsImportableUrl(string url) =>
        url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    private static string Decode(string s) => WebUtility.HtmlDecode(TagRegex().Replace(s, "")).Trim();

    [GeneratedRegex(
        @"<DT>\s*<H3[^>]*>(?<folder>.*?)</H3>|<A\s[^>]*?HREF=""(?<href>[^""]*)""[^>]*>(?<title>.*?)</A>|(?<open><DL[^>]*>)|(?<close></DL>)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HtmlToken();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex TagRegex();
}
