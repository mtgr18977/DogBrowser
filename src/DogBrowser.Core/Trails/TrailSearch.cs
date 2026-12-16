using System.Globalization;
using System.Text;

namespace DogBrowser.Core.Trails;

/// <summary>One search hit: the node and the titles of its ancestors, for a breadcrumb.</summary>
public sealed record TrailSearchResult(TrailNode Node, IReadOnlyList<string> Path, bool IsClosed);

/// <summary>
/// Finds pages, farejadas and folders by title or address. Accents and case are ignored
/// ("medico" finds "Médico"), and every word typed must appear.
/// </summary>
public static class TrailSearch
{
    public static IReadOnlyList<TrailSearchResult> Search(TrailStore store, string query, int max = 50, bool includeClosed = true)
    {
        var words = Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return [];

        var hits = new List<(TrailNode Node, int Score)>();
        foreach (var node in store.All)
        {
            if (!node.IsOpen && (!includeClosed || node.Kind != NodeKind.Page))
                continue;
            var title = Fold(node.DisplayTitle);
            var url = Fold(StripScheme(node.Url));
            var score = 0;
            var all = true;
            foreach (var w in words)
            {
                if (title.StartsWith(w, StringComparison.Ordinal) || title.Contains(" " + w, StringComparison.Ordinal))
                    score += 4; // starts a word in the title
                else if (title.Contains(w, StringComparison.Ordinal))
                    score += 3;
                else if (url.StartsWith(w, StringComparison.Ordinal) || url.StartsWith("www." + w, StringComparison.Ordinal))
                    score += 2; // the site itself
                else if (url.Contains(w, StringComparison.Ordinal))
                    score += 1;
                else
                {
                    all = false;
                    break;
                }
            }
            if (!all)
                continue;
            if (node.IsOpen)
                score += 10; // open pages before closed ones
            if (node.Kind != NodeKind.Page)
                score += 1;
            hits.Add((node, score));
        }

        return hits
            .OrderByDescending(h => h.Score)
            .ThenByDescending(h => h.Node.LastVisitedAt ?? h.Node.CreatedAt)
            .Take(max)
            .Select(h => new TrailSearchResult(
                h.Node,
                store.GetAncestors(h.Node.Id).Reverse().Select(a => a.DisplayTitle).ToList(),
                !h.Node.IsOpen))
            .ToList();
    }

    private static string StripScheme(string? url)
    {
        if (string.IsNullOrEmpty(url))
            return "";
        var i = url.IndexOf("://", StringComparison.Ordinal);
        return i >= 0 ? url[(i + 3)..] : url;
    }

    /// <summary>Lower case, no accents, single spaces.</summary>
    public static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var sb = new StringBuilder(text.Length);
        var lastSpace = true;
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            if (char.IsWhiteSpace(c))
            {
                if (!lastSpace)
                    sb.Append(' ');
                lastSpace = true;
                continue;
            }
            sb.Append(char.ToLowerInvariant(c));
            lastSpace = false;
        }
        return sb.ToString().TrimEnd();
    }
}
