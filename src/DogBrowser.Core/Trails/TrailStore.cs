using DogBrowser.Core.Navigation;
using DogBrowser.Core.Persistence;

namespace DogBrowser.Core.Trails;

/// <summary>
/// The single source of truth for the Farejadas tree. The UI only reads from it,
/// the navigation router only writes to it, and every change is persisted before
/// <see cref="Changed"/> is raised. Not thread-safe: use it from the UI thread.
/// </summary>
public sealed class TrailStore
{
    public const string DefaultTrailheadTitle = "Minha farejada";

    private readonly ITrailRepository _repo;
    private readonly TimeProvider _clock;
    private readonly Dictionary<long, TrailNode> _nodes = new();
    private readonly Dictionary<long, List<TrailNode>> _children = new();
    private readonly List<TrailNode> _roots = new();
    private readonly Dictionary<string, HashSet<long>> _urlIndex = new();
    private long _nextId = 1;

    public TrailStore(ITrailRepository repo, TimeProvider? clock = null)
    {
        _repo = repo;
        _clock = clock ?? TimeProvider.System;
        foreach (var node in repo.LoadAll())
        {
            _nodes[node.Id] = node;
            _nextId = Math.Max(_nextId, node.Id + 1);
        }
        // Orphans (parent row missing) become roots rather than vanish.
        foreach (var node in _nodes.Values)
        {
            if (node.ParentId is { } pid && !_nodes.ContainsKey(pid))
                node.ParentId = null;
            ChildList(node.ParentId).Add(node);
            Index(node);
        }
        foreach (var list in _children.Values.Append(_roots))
            list.Sort(BySortKey);
    }

    /// <summary>Raised after each change has been written to the repository.</summary>
    public event EventHandler<TrailChange>? Changed;

    public int Count => _nodes.Count;

    public IEnumerable<TrailNode> All => _nodes.Values;

    public TrailNode? Get(long id) => _nodes.GetValueOrDefault(id);

    public TrailNode GetRequired(long id) =>
        _nodes.TryGetValue(id, out var n) ? n : throw new KeyNotFoundException($"Node {id} does not exist.");

    public IReadOnlyList<TrailNode> GetChildren(long? parentId, bool includeClosed = false)
    {
        var list = parentId is null ? _roots : _children.GetValueOrDefault(parentId.Value);
        if (list is null)
            return [];
        return includeClosed ? list.ToList() : list.Where(n => n.IsOpen).ToList();
    }

    public IEnumerable<TrailNode> GetDescendants(long id, bool includeClosed = true)
    {
        var stack = new Stack<TrailNode>(GetChildren(id, includeClosed).Reverse());
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            yield return n;
            foreach (var c in GetChildren(n.Id, includeClosed).Reverse())
                stack.Push(c);
        }
    }

    /// <summary>Ancestors from the parent up to the root.</summary>
    public IEnumerable<TrailNode> GetAncestors(long id)
    {
        var current = Get(id);
        while (current?.ParentId is { } pid && Get(pid) is { } parent)
        {
            yield return parent;
            current = parent;
        }
    }

    /// <summary>The trailhead a node belongs to (itself if it is one), or null.</summary>
    public TrailNode? GetTrailheadOf(long id)
    {
        var node = Get(id);
        if (node is null)
            return null;
        if (node.Kind == NodeKind.Trailhead)
            return node;
        return GetAncestors(id).FirstOrDefault(a => a.Kind == NodeKind.Trailhead);
    }

    /// <summary>An open page with the same address, if any (see <see cref="UrlNormalizer"/>).</summary>
    public TrailNode? FindOpenPageByUrl(string url, long? excludeId = null)
    {
        var key = UrlNormalizer.Normalize(url);
        if (key is null || !_urlIndex.TryGetValue(key, out var ids))
            return null;
        return ids.Where(id => id != excludeId).Select(Get)
            .Where(n => n is { IsOpen: true })
            .OrderByDescending(n => n!.LastVisitedAt ?? n.CreatedAt)
            .FirstOrDefault();
    }

    /// <summary>Makes sure there is at least one open trailhead and returns the first one.</summary>
    public TrailNode EnsureTrailhead()
    {
        return All.Where(n => n.Kind == NodeKind.Trailhead && n.IsOpen).OrderBy(n => n.SortKey).FirstOrDefault()
               ?? CreateTrailhead(DefaultTrailheadTitle);
    }

    public TrailNode CreateTrailhead(string title, long? folderId = null) =>
        Insert(new TrailNode { Kind = NodeKind.Trailhead, Title = title }, folderId, afterId: null);

    public TrailNode CreateFolder(string title, long? parentId = null) =>
        Insert(new TrailNode { Kind = NodeKind.Folder, Title = title }, parentId, afterId: null);

    /// <summary>Adds a page as the last child of <paramref name="parentId"/>. The trail grows in the order you browse.</summary>
    public TrailNode AddChildPage(long parentId, string url, string? title = null)
    {
        GetRequired(parentId);
        return Insert(NewPage(url, title), parentId, afterId: null);
    }

    /// <summary>Adds a page right after <paramref name="siblingId"/>, under the same parent (a side trail).</summary>
    public TrailNode AddSiblingPage(long siblingId, string url, string? title = null)
    {
        var sibling = GetRequired(siblingId);
        return Insert(NewPage(url, title), sibling.ParentId, afterId: siblingId);
    }

    /// <summary>Updates a page after the web view navigated in place or learned its title or icon.</summary>
    public void UpdatePage(long id, string? url = null, string? title = null, string? faviconUrl = null)
    {
        var node = GetRequired(id);
        var changed = false;
        if (url is not null && url != node.Url)
        {
            Unindex(node);
            node.Url = url;
            Index(node);
            changed = true;
        }
        if (title is not null && title != node.Title)
        {
            node.Title = title;
            changed = true;
        }
        if (faviconUrl is not null && faviconUrl != node.FaviconUrl)
        {
            node.FaviconUrl = faviconUrl;
            changed = true;
        }
        if (changed)
            Save(TrailChangeKind.Updated, node);
    }

    public void MarkVisited(long id)
    {
        var node = GetRequired(id);
        node.LastVisitedAt = _clock.GetUtcNow();
        Save(TrailChangeKind.Updated, node);
    }

    public void SetScroll(long id, double scrollY)
    {
        var node = GetRequired(id);
        if (Math.Abs(node.ScrollY - scrollY) < 0.5)
            return;
        node.ScrollY = scrollY;
        _repo.Upsert([node]); // Not worth a UI event.
    }

    public void Rename(long id, string title)
    {
        var node = GetRequired(id);
        node.Title = title.Trim();
        Save(TrailChangeKind.Updated, node);
    }

    public void SetEmoji(long id, string? emoji)
    {
        var node = GetRequired(id);
        node.Emoji = string.IsNullOrWhiteSpace(emoji) ? null : emoji.Trim();
        Save(TrailChangeKind.Updated, node);
    }

    public void SetNote(long id, string? note)
    {
        var node = GetRequired(id);
        node.Note = string.IsNullOrWhiteSpace(note) ? null : note;
        Save(TrailChangeKind.Updated, node);
    }

    /// <summary>
    /// The node to show after <paramref name="id"/> is closed: the previous open sibling,
    /// else the next one, else the parent.
    /// </summary>
    public TrailNode? SuggestFocusAfterClose(long id)
    {
        var node = GetRequired(id);
        var siblings = GetChildren(node.ParentId);
        var index = siblings.ToList().FindIndex(n => n.Id == id);
        if (index > 0)
            return LastOpenDescendantOrSelf(siblings[index - 1]);
        if (index >= 0 && index + 1 < siblings.Count)
            return siblings[index + 1];
        return node.ParentId is { } pid ? Get(pid) : null;
    }

    /// <summary>
    /// Closes a node and every open node below it. They stay in the store with
    /// <see cref="TrailNode.ClosedAt"/> set, so <see cref="ReopenLastClosed"/> can bring them back.
    /// </summary>
    public IReadOnlyList<TrailNode> Close(long id)
    {
        var node = GetRequired(id);
        if (!node.IsOpen)
            return [];
        var now = _clock.GetUtcNow();
        var closed = new List<TrailNode> { node };
        closed.AddRange(GetDescendants(id, includeClosed: false));
        foreach (var n in closed)
        {
            n.ClosedAt = now;
            Unindex(n);
        }
        _repo.Upsert(closed);
        Changed?.Invoke(this, new TrailChange(TrailChangeKind.Closed, node));
        return closed;
    }

    /// <summary>The most recently closed subtrees, newest first, for a "recently closed" menu.</summary>
    public IReadOnlyList<TrailNode> RecentlyClosed(int max = 20) =>
        _nodes.Values
            .Where(n => !n.IsOpen && (n.ParentId is null || Get(n.ParentId.Value)!.ClosedAt != n.ClosedAt))
            .OrderByDescending(n => n.ClosedAt)
            .Take(max)
            .ToList();

    /// <summary>Undo the last close: reopens the subtree exactly as it was closed.</summary>
    public TrailNode? ReopenLastClosed() => RecentlyClosed(1).FirstOrDefault() is { } root ? Reopen(root.Id) : null;

    /// <summary>Reopens a closed node, the nodes closed together with it, and any closed ancestors.</summary>
    public TrailNode Reopen(long id)
    {
        var node = GetRequired(id);
        if (node.IsOpen)
            return node;
        var stamp = node.ClosedAt;
        var reopened = new List<TrailNode> { node };
        reopened.AddRange(GetDescendants(id).Where(d => d.ClosedAt == stamp));
        reopened.AddRange(GetAncestors(id).Where(a => !a.IsOpen));
        foreach (var n in reopened)
        {
            n.ClosedAt = null;
            Index(n);
        }
        _repo.Upsert(reopened);
        Changed?.Invoke(this, new TrailChange(TrailChangeKind.Reopened, node));
        return node;
    }

    /// <summary>
    /// Moves a node to <paramref name="newParentId"/> at position <paramref name="index"/>
    /// among its open siblings. A node cannot be moved inside itself.
    /// </summary>
    public void Move(long id, long? newParentId, int index)
    {
        var node = GetRequired(id);
        if (newParentId is { } target && (target == id || GetAncestors(target).Any(a => a.Id == id)))
            throw new InvalidOperationException("A node cannot be moved inside itself.");
        if (newParentId is { } p)
            GetRequired(p);

        var oldParent = node.ParentId;
        ChildList(oldParent).Remove(node);
        // Translate the index among open siblings into a position in the full list,
        // so closed nodes keep their place for undo.
        var open = GetChildren(newParentId);
        index = Math.Clamp(index, 0, open.Count);
        var full = ChildList(newParentId);
        var position = index < open.Count ? full.IndexOf(open[index]) : full.Count;
        node.ParentId = newParentId;
        node.SortKey = KeyAt(newParentId, position);
        InsertSorted(ChildList(newParentId), node);
        _repo.Upsert([node]);
        Changed?.Invoke(this, new TrailChange(TrailChangeKind.Moved, node, oldParent));
    }

    /// <summary>Removes a node and its whole subtree for good. Used to purge old closed pages.</summary>
    public void Delete(long id)
    {
        var node = GetRequired(id);
        var doomed = GetDescendants(id).Prepend(node).ToList();
        foreach (var n in doomed)
        {
            Unindex(n);
            _nodes.Remove(n.Id);
            _children.Remove(n.Id);
        }
        ChildList(node.ParentId).Remove(node);
        _repo.Delete(doomed.Select(n => n.Id));
        Changed?.Invoke(this, new TrailChange(TrailChangeKind.Deleted, node, node.ParentId));
    }

    /// <summary>Deletes closed subtrees closed before <paramref name="cutoff"/>.</summary>
    public int PurgeClosedBefore(DateTimeOffset cutoff)
    {
        var roots = _nodes.Values.Where(n => n.ClosedAt < cutoff &&
                                             (n.ParentId is null || Get(n.ParentId.Value)!.ClosedAt is null || Get(n.ParentId.Value)!.ClosedAt >= cutoff))
            .ToList();
        foreach (var r in roots)
            Delete(r.Id);
        return roots.Count;
    }

    // ---- internals ----

    private TrailNode NewPage(string url, string? title) => new() { Kind = NodeKind.Page, Url = url, Title = title ?? "" };

    private TrailNode Insert(TrailNode node, long? parentId, long? afterId)
    {
        node.Id = _nextId++;
        node.ParentId = parentId;
        node.CreatedAt = _clock.GetUtcNow();

        var siblings = ChildList(parentId);
        var after = afterId is { } a ? siblings.FindIndex(s => s.Id == a) : -1;
        node.SortKey = KeyAt(parentId, after >= 0 ? after + 1 : siblings.Count);

        _nodes[node.Id] = node;
        InsertSorted(ChildList(parentId), node);
        Index(node);
        Save(TrailChangeKind.Added, node);
        return node;
    }

    /// <summary>A sort key that places a node at <paramref name="position"/> in the full sibling list.</summary>
    private double KeyAt(long? parentId, int position)
    {
        var list = ChildList(parentId);
        position = Math.Clamp(position, 0, list.Count);
        if (list.Count == 0)
            return 1;
        if (position == 0)
            return list[0].SortKey - 1;
        if (position == list.Count)
            return list[^1].SortKey + 1;
        double lo = list[position - 1].SortKey, hi = list[position].SortKey;
        if (hi - lo < 1e-9)
        {
            Rebalance(parentId);
            lo = list[position - 1].SortKey;
            hi = list[position].SortKey;
        }
        return (lo + hi) / 2;
    }

    private void Rebalance(long? parentId)
    {
        var list = ChildList(parentId);
        for (var i = 0; i < list.Count; i++)
            list[i].SortKey = i + 1;
        _repo.Upsert(list);
    }

    private List<TrailNode> ChildList(long? parentId)
    {
        if (parentId is null)
            return _roots;
        if (!_children.TryGetValue(parentId.Value, out var list))
            _children[parentId.Value] = list = new List<TrailNode>();
        return list;
    }

    private static void InsertSorted(List<TrailNode> list, TrailNode node)
    {
        var i = list.FindIndex(n => n.SortKey > node.SortKey);
        if (i < 0)
            list.Add(node);
        else
            list.Insert(i, node);
    }

    private static int BySortKey(TrailNode a, TrailNode b) => a.SortKey.CompareTo(b.SortKey);

    private TrailNode LastOpenDescendantOrSelf(TrailNode node)
    {
        // Mirrors moving "up" in an outline: the visually previous row.
        var current = node;
        while (GetChildren(current.Id) is { Count: > 0 } kids)
            current = kids[^1];
        return current;
    }

    private void Index(TrailNode node)
    {
        if (node.Kind != NodeKind.Page || !node.IsOpen || UrlNormalizer.Normalize(node.Url) is not { } key)
            return;
        if (!_urlIndex.TryGetValue(key, out var set))
            _urlIndex[key] = set = new HashSet<long>();
        set.Add(node.Id);
    }

    private void Unindex(TrailNode node)
    {
        if (UrlNormalizer.Normalize(node.Url) is { } key && _urlIndex.TryGetValue(key, out var set))
        {
            set.Remove(node.Id);
            if (set.Count == 0)
                _urlIndex.Remove(key);
        }
    }

    private void Save(TrailChangeKind kind, TrailNode node)
    {
        _repo.Upsert([node]);
        Changed?.Invoke(this, new TrailChange(kind, node));
    }
}
