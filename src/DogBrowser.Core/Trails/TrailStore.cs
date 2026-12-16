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
        var missingUid = new List<TrailNode>();
        foreach (var node in repo.LoadAll())
        {
            if (string.IsNullOrEmpty(node.Uid))
            {
                node.Uid = NewUid();
                if (node.UpdatedAt == default)
                    node.UpdatedAt = node.CreatedAt;
                missingUid.Add(node);
            }
            _nodes[node.Id] = node;
            _nextId = Math.Max(_nextId, node.Id + 1);
        }
        RebuildIndexes(out var orphans);
        missingUid.AddRange(orphans);
        if (missingUid.Count > 0)
            repo.Upsert(missingUid.Distinct());
    }

    /// <summary>
    /// Rebuilds child lists and the URL index from <see cref="_nodes"/>. Nodes whose parent
    /// is missing become roots rather than vanish; they are returned so they can be saved.
    /// </summary>
    private void RebuildIndexes(out List<TrailNode> orphans)
    {
        orphans = new List<TrailNode>();
        _children.Clear();
        _roots.Clear();
        _urlIndex.Clear();
        foreach (var node in _nodes.Values)
        {
            if (node.ParentId is { } pid && !_nodes.ContainsKey(pid))
            {
                node.ParentId = null;
                orphans.Add(node);
            }
            ChildList(node.ParentId).Add(node);
            Index(node);
        }
        foreach (var list in _children.Values.Append(_roots))
            list.Sort(BySortKey);
    }

    private static string NewUid() => Guid.NewGuid().ToString("N");

    /// <summary>Raised after each change has been written to the repository.</summary>
    public event EventHandler<TrailChange>? Changed;

    /// <summary>Raised after changes from another computer were merged: re-read the whole tree.</summary>
    public event EventHandler? Reloaded;

    public IReadOnlyList<Tombstone> Tombstones => _repo.LoadTombstones();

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

    /// <summary>Every open page, in the order the sidebar shows them (depth first, siblings by order).</summary>
    public IReadOnlyList<TrailNode> OpenPagesInTreeOrder()
    {
        var result = new List<TrailNode>();
        void Walk(long? parentId)
        {
            foreach (var child in GetChildren(parentId))
            {
                if (child.Kind == NodeKind.Page)
                    result.Add(child);
                Walk(child.Id);
            }
        }
        Walk(null);
        return result;
    }

    /// <summary>
    /// The open page before or after <paramref name="id"/> in sidebar order, wrapping around
    /// (Ctrl+Tab and Ctrl+Shift+Tab). Null when there is no other open page.
    /// </summary>
    public TrailNode? NextOpenPage(long? id, bool backwards = false)
    {
        var pages = OpenPagesInTreeOrder();
        if (pages.Count == 0)
            return null;
        var i = id is { } current ? pages.ToList().FindIndex(p => p.Id == current) : -1;
        if (i < 0)
            return backwards ? pages[^1] : pages[0];
        if (pages.Count == 1)
            return null;
        return pages[(i + (backwards ? pages.Count - 1 : 1)) % pages.Count];
    }

    /// <summary>The page this page was opened from (its parent), when the parent is an open page.</summary>
    public TrailNode? ParentPage(long id) =>
        Get(id)?.ParentId is { } pid && Get(pid) is { Kind: NodeKind.Page, IsOpen: true } parent ? parent : null;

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
        if (changed)
            node.UpdatedAt = _clock.GetUtcNow(); // the icon alone is not worth syncing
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
        node.UpdatedAt = _clock.GetUtcNow();
        Save(TrailChangeKind.Updated, node);
    }

    public void SetEmoji(long id, string? emoji)
    {
        var node = GetRequired(id);
        node.Emoji = string.IsNullOrWhiteSpace(emoji) ? null : emoji.Trim();
        node.UpdatedAt = _clock.GetUtcNow();
        Save(TrailChangeKind.Updated, node);
    }

    public void SetNote(long id, string? note)
    {
        var node = GetRequired(id);
        node.Note = string.IsNullOrWhiteSpace(note) ? null : note;
        node.UpdatedAt = _clock.GetUtcNow();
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
            n.UpdatedAt = now;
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
        var reopenedAt = _clock.GetUtcNow();
        foreach (var n in reopened)
        {
            n.ClosedAt = null;
            n.UpdatedAt = reopenedAt;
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
        node.UpdatedAt = _clock.GetUtcNow();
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
        var at = _clock.GetUtcNow();
        _repo.AddTombstones(doomed.Select(n => new Tombstone(n.Uid, at)));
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

    // ---- sync ----

    /// <summary>Every node, closed ones included, in the portable form used by sync.</summary>
    public IReadOnlyList<RemoteNode> ExportForSync() =>
        _nodes.Values.Select(n => new RemoteNode(
            n.Uid,
            n.ParentId is { } p && Get(p) is { } parent ? parent.Uid : null,
            n.SortKey, n.Kind, n.Title, n.Url, n.Emoji, n.Note, n.FaviconUrl,
            n.CreatedAt, n.ClosedAt, n.UpdatedAt)).ToList();

    /// <summary>
    /// Merges nodes and tombstones from another computer. For each node the most recent
    /// change wins (by <see cref="TrailNode.UpdatedAt"/>). A move that would put a node inside
    /// itself is ignored. Raises <see cref="Reloaded"/> once if anything changed.
    /// </summary>
    /// <returns>How many local nodes were created, changed or deleted.</returns>
    public int ApplyRemote(IEnumerable<RemoteNode> nodes, IEnumerable<Tombstone> tombstones)
    {
        var byUid = _nodes.Values.ToDictionary(n => n.Uid);
        var localTombs = _repo.LoadTombstones().ToDictionary(t => t.Uid);
        var changed = new Dictionary<long, TrailNode>();
        var parentOf = new Dictionary<long, string?>();

        foreach (var r in nodes)
        {
            if (string.IsNullOrEmpty(r.Uid))
                continue;
            if (localTombs.TryGetValue(r.Uid, out var tomb) && tomb.DeletedAt >= r.UpdatedAt)
                continue;
            // Another computer's file is outside input: keep only web addresses (no file://, javascript:...).
            var remoteUrl = DogBrowser.Core.Navigation.UrlSafety.WebOrNull(r.Url);
            var remoteFavicon = DogBrowser.Core.Navigation.UrlSafety.IsWeb(r.FaviconUrl) ? r.FaviconUrl : null;
            if (byUid.TryGetValue(r.Uid, out var local))
            {
                if (r.UpdatedAt <= local.UpdatedAt)
                    continue;
                if (local.Url != remoteUrl)
                    Unindex(local);
            }
            else
            {
                local = new TrailNode { Id = _nextId++, Uid = r.Uid, FaviconUrl = remoteFavicon };
                _nodes[local.Id] = local;
                byUid[r.Uid] = local;
            }
            local.Kind = r.Kind;
            local.Title = r.Title;
            local.Url = remoteUrl;
            local.Emoji = r.Emoji;
            local.Note = r.Note;
            local.CreatedAt = r.CreatedAt;
            local.ClosedAt = r.ClosedAt;
            local.SortKey = r.SortKey;
            local.UpdatedAt = r.UpdatedAt;
            local.FaviconUrl ??= remoteFavicon;
            parentOf[local.Id] = r.ParentUid;
            changed[local.Id] = local;
        }

        foreach (var (id, parentUid) in parentOf)
        {
            long? newParent = parentUid is not null && byUid.TryGetValue(parentUid, out var p) ? p.Id : null;
            if (newParent is { } np && (np == id || IsAncestor(id, np)))
                continue; // concurrent moves would make a cycle: keep the local place
            _nodes[id].ParentId = newParent;
        }

        var deleted = new List<TrailNode>();
        var newTombs = new List<Tombstone>();
        foreach (var t in tombstones)
        {
            if (!localTombs.TryGetValue(t.Uid, out var known) || known.DeletedAt < t.DeletedAt)
                newTombs.Add(t);
            if (byUid.TryGetValue(t.Uid, out var n) && _nodes.ContainsKey(n.Id) && n.UpdatedAt <= t.DeletedAt)
            {
                _nodes.Remove(n.Id);
                changed.Remove(n.Id);
                deleted.Add(n);
            }
        }

        if (changed.Count == 0 && deleted.Count == 0)
        {
            if (newTombs.Count > 0)
                _repo.AddTombstones(newTombs);
            return 0;
        }

        RebuildIndexes(out var orphans);
        foreach (var o in orphans)
            changed[o.Id] = o;
        _repo.Upsert(changed.Values);
        if (deleted.Count > 0)
            _repo.Delete(deleted.Select(d => d.Id));
        if (newTombs.Count > 0)
            _repo.AddTombstones(newTombs);
        Reloaded?.Invoke(this, EventArgs.Empty);
        return changed.Count + deleted.Count;
    }

    /// <summary>True if <paramref name="ancestorId"/> is above <paramref name="id"/> in the tree.</summary>
    private bool IsAncestor(long ancestorId, long id)
    {
        var current = _nodes.GetValueOrDefault(id);
        for (var guard = 0; current?.ParentId is { } pid && guard < 10_000; guard++)
        {
            if (pid == ancestorId)
                return true;
            current = _nodes.GetValueOrDefault(pid);
        }
        return false;
    }

    // ---- internals ----

    private TrailNode NewPage(string url, string? title) => new() { Kind = NodeKind.Page, Url = url, Title = title ?? "" };

    private TrailNode Insert(TrailNode node, long? parentId, long? afterId)
    {
        node.Id = _nextId++;
        node.Uid = NewUid();
        node.ParentId = parentId;
        node.CreatedAt = _clock.GetUtcNow();
        node.UpdatedAt = node.CreatedAt;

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
        var now = _clock.GetUtcNow();
        for (var i = 0; i < list.Count; i++)
        {
            list[i].SortKey = i + 1;
            list[i].UpdatedAt = now;
        }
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
