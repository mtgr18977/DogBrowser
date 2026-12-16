using System.Text;
using System.Text.RegularExpressions;

namespace DogBrowser.Core.Trails;

/// <summary>
/// Exports a subtree as a nested Markdown list (links and structure preserved) and
/// imports such lists back, e.g. from Notion, Obsidian or Apple Notes exports.
/// </summary>
public static partial class MarkdownTrails
{
    public static string Export(TrailStore store, long rootId, bool includeRoot = true)
    {
        var sb = new StringBuilder();
        var root = store.GetRequired(rootId);
        if (includeRoot)
        {
            WriteLine(sb, root, 0);
            WriteChildren(sb, store, root.Id, 1);
        }
        else
        {
            WriteChildren(sb, store, root.Id, 0);
        }
        return sb.ToString();
    }

    private static void WriteChildren(StringBuilder sb, TrailStore store, long parentId, int depth)
    {
        foreach (var child in store.GetChildren(parentId))
        {
            WriteLine(sb, child, depth);
            WriteChildren(sb, store, child.Id, depth + 1);
        }
    }

    private static void WriteLine(StringBuilder sb, TrailNode node, int depth)
    {
        sb.Append(' ', depth * 2).Append("- ");
        var title = Escape(node.DisplayTitle.Length > 0 ? node.DisplayTitle : node.Url ?? "");
        if (node.Url is { Length: > 0 } url)
            sb.Append('[').Append(title).Append("](").Append(url.Replace(")", "%29").Replace(" ", "%20")).Append(')');
        else
            sb.Append(title);
        sb.Append('\n');
    }

    private static string Escape(string s) => s.Replace("[", "\\[").Replace("]", "\\]");

    /// <summary>
    /// Imports a nested Markdown list under <paramref name="parentId"/>. Items with a link
    /// become pages; items without one become folders. Returns the nodes created at the top level.
    /// </summary>
    public static IReadOnlyList<TrailNode> Import(TrailStore store, long parentId, string markdown)
    {
        var top = new List<TrailNode>();
        // Stack of (indent, nodeId) for the current path.
        var stack = new List<(int Indent, long Id)>();
        foreach (var raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            var m = ListItem().Match(raw);
            if (!m.Success)
                continue;
            var indent = m.Groups["indent"].Value.Replace("\t", "    ").Length;
            var text = m.Groups["text"].Value.Trim();
            while (stack.Count > 0 && stack[^1].Indent >= indent)
                stack.RemoveAt(stack.Count - 1);
            var parent = stack.Count > 0 ? stack[^1].Id : parentId;

            TrailNode node;
            var link = Link().Match(text);
            var bare = text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            if (link.Success && DogBrowser.Core.Navigation.UrlSafety.IsWeb(link.Groups["url"].Value))
                node = store.AddChildPage(parent, link.Groups["url"].Value, Unescape(link.Groups["title"].Value));
            else if (bare)
                node = store.AddChildPage(parent, text);
            else if (link.Success) // [title](file:...) or javascript:: keep the title, not the address
                node = store.CreateFolder(Unescape(link.Groups["title"].Value), parent);
            else
            {
                node = store.CreateFolder(Unescape(text), parent);
            }
            if (stack.Count == 0)
                top.Add(node);
            stack.Add((indent, node.Id));
        }
        return top;
    }

    private static string Unescape(string s) => s.Replace("\\[", "[").Replace("\\]", "]");

    [GeneratedRegex(@"^(?<indent>[ \t]*)(?:[-*+]|\d+[.)])\s+(?:\[[ xX]\]\s+)?(?<text>.+)$")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"^\[(?<title>(?:\\.|[^\]\\])*)\]\((?<url>[^)\s]+)\)")]
    private static partial Regex Link();
}
