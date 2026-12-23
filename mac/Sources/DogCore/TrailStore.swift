import Foundation

/// The single source of truth for the Farejadas tree: a port of the Windows TrailStore with the
/// same rules (fractional sort keys, close keeps nodes for undo, most recent change wins in sync).
/// Every change is persisted before observers hear about it. Not thread-safe: use it from the main thread.
public final class TrailStore {
    public static let defaultTrailheadTitle = "Minha farejada"

    private let repo: TrailRepository
    private let clock: () -> Stamp
    private var nodes: [Int64: TrailNode] = [:]
    private var children: [Int64: [TrailNode]] = [:]
    private var roots: [TrailNode] = []
    private var urlIndex: [String: Set<Int64>] = [:]
    private var nextId: Int64 = 1
    private var changeObservers: [(TrailChange) -> Void] = []
    private var reloadObservers: [() -> Void] = []

    public init(repo: TrailRepository, clock: @escaping () -> Stamp = { .now() }) {
        self.repo = repo
        self.clock = clock
        var missingUid: [TrailNode] = []
        for node in repo.loadAll() {
            if node.uid.isEmpty {
                node.uid = Self.newUid()
                if node.updatedAt.isZero { node.updatedAt = node.createdAt }
                missingUid.append(node)
            }
            nodes[node.id] = node
            nextId = max(nextId, node.id + 1)
        }
        let orphans = rebuildIndexes()
        missingUid.append(contentsOf: orphans.filter { o in !missingUid.contains { $0 === o } })
        if !missingUid.isEmpty { repo.upsert(missingUid) }
    }

    /// Called after each change has been written.
    public func onChange(_ f: @escaping (TrailChange) -> Void) { changeObservers.append(f) }

    /// Called after changes from another computer were merged: re-read the whole tree.
    public func onReload(_ f: @escaping () -> Void) { reloadObservers.append(f) }

    static func newUid() -> String { UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased() }

    /// Rebuilds child lists and the URL index. Nodes whose parent is missing become roots; they are returned to be saved.
    @discardableResult
    private func rebuildIndexes() -> [TrailNode] {
        var orphans: [TrailNode] = []
        children.removeAll()
        roots.removeAll()
        urlIndex.removeAll()
        for node in nodes.values {
            if let pid = node.parentId, nodes[pid] == nil {
                node.parentId = nil
                orphans.append(node)
            }
            appendChild(node)
            index(node)
        }
        roots.sort(by: Self.bySortKey)
        for k in children.keys { children[k]!.sort(by: Self.bySortKey) }
        return orphans
    }

    public var tombstones: [Tombstone] { repo.loadTombstones() }
    public var count: Int { nodes.count }
    public var all: [TrailNode] { Array(nodes.values) }

    public func get(_ id: Int64) -> TrailNode? { nodes[id] }

    public func children(of parentId: Int64?, includeClosed: Bool = false) -> [TrailNode] {
        let list = parentId.map { children[$0] ?? [] } ?? roots
        return includeClosed ? list : list.filter(\.isOpen)
    }

    public func descendants(of id: Int64, includeClosed: Bool = true) -> [TrailNode] {
        var result: [TrailNode] = []
        var stack = Array(children(of: id, includeClosed: includeClosed).reversed())
        while let n = stack.popLast() {
            result.append(n)
            stack.append(contentsOf: children(of: n.id, includeClosed: includeClosed).reversed())
        }
        return result
    }

    /// Ancestors from the parent up to the root.
    public func ancestors(of id: Int64) -> [TrailNode] {
        var result: [TrailNode] = []
        var current = nodes[id]
        while let pid = current?.parentId, let parent = nodes[pid] {
            result.append(parent)
            current = parent
            if result.count > 10_000 { break }
        }
        return result
    }

    /// Every open page, in sidebar order (depth first, siblings by order).
    public func openPagesInTreeOrder() -> [TrailNode] {
        var result: [TrailNode] = []
        func walk(_ parent: Int64?) {
            for child in children(of: parent) {
                if child.kind == .page { result.append(child) }
                walk(child.id)
            }
        }
        walk(nil)
        return result
    }

    /// The open page before or after `id` in sidebar order, wrapping around (Ctrl+Tab).
    public func nextOpenPage(after id: Int64?, backwards: Bool = false) -> TrailNode? {
        let pages = openPagesInTreeOrder()
        guard !pages.isEmpty else { return nil }
        guard let id, let i = pages.firstIndex(where: { $0.id == id }) else { return backwards ? pages.last : pages.first }
        if pages.count == 1 { return nil }
        return pages[(i + (backwards ? pages.count - 1 : 1)) % pages.count]
    }

    /// The page this page was opened from, when the parent is an open page.
    public func parentPage(of id: Int64) -> TrailNode? {
        guard let pid = nodes[id]?.parentId, let p = nodes[pid], p.kind == .page, p.isOpen else { return nil }
        return p
    }

    /// The farejada a node belongs to (itself if it is one).
    public func trailhead(of id: Int64) -> TrailNode? {
        guard let node = nodes[id] else { return nil }
        if node.kind == .trailhead { return node }
        return ancestors(of: id).first { $0.kind == .trailhead }
    }

    /// An open page with the same address, if any.
    public func findOpenPage(byUrl url: String, excluding excludeId: Int64? = nil) -> TrailNode? {
        guard let key = UrlNormalizer.normalize(url), let ids = urlIndex[key] else { return nil }
        return ids.filter { $0 != excludeId }.compactMap { nodes[$0] }.filter(\.isOpen)
            .max { ($0.lastVisitedAt ?? $0.createdAt) < ($1.lastVisitedAt ?? $1.createdAt) }
    }

    /// Makes sure there is at least one open farejada and returns the first one.
    @discardableResult
    public func ensureTrailhead() -> TrailNode {
        nodes.values.filter { $0.kind == .trailhead && $0.isOpen }.min { $0.sortKey < $1.sortKey }
            ?? createTrailhead(title: Self.defaultTrailheadTitle)
    }

    @discardableResult
    public func createTrailhead(title: String, folderId: Int64? = nil) -> TrailNode {
        let n = TrailNode(); n.kind = .trailhead; n.title = title
        return insert(n, parentId: folderId, afterId: nil)
    }

    @discardableResult
    public func createFolder(title: String, parentId: Int64? = nil) -> TrailNode {
        let n = TrailNode(); n.kind = .folder; n.title = title
        return insert(n, parentId: parentId, afterId: nil)
    }

    /// Adds a page as the last child of the parent. The trail grows in the order you browse.
    @discardableResult
    public func addChildPage(parentId: Int64, url: String, title: String? = nil) -> TrailNode {
        precondition(nodes[parentId] != nil, "Node \(parentId) does not exist.")
        return insert(newPage(url, title), parentId: parentId, afterId: nil)
    }

    /// Adds a page right after a sibling, under the same parent (a side trail).
    @discardableResult
    public func addSiblingPage(siblingId: Int64, url: String, title: String? = nil) -> TrailNode {
        let sibling = nodes[siblingId]!
        return insert(newPage(url, title), parentId: sibling.parentId, afterId: siblingId)
    }

    /// Updates a page after the web view navigated in place or learned its title or icon.
    public func updatePage(_ id: Int64, url: String? = nil, title: String? = nil, faviconUrl: String? = nil) {
        guard let node = nodes[id] else { return }
        var changed = false
        if let url, url != node.url {
            unindex(node)
            node.url = url
            index(node)
            changed = true
        }
        if let title, title != node.title {
            node.title = title
            changed = true
        }
        if changed { node.updatedAt = clock() } // the icon alone is not worth syncing
        if let faviconUrl, faviconUrl != node.faviconUrl {
            node.faviconUrl = faviconUrl
            changed = true
        }
        if changed { save(.updated, node) }
    }

    public func markVisited(_ id: Int64) {
        guard let node = nodes[id] else { return }
        node.lastVisitedAt = clock()
        save(.updated, node)
    }

    public func setScroll(_ id: Int64, _ y: Double) {
        guard let node = nodes[id], abs(node.scrollY - y) >= 0.5 else { return }
        node.scrollY = y
        repo.upsert([node])
    }

    public func rename(_ id: Int64, _ title: String) {
        guard let node = nodes[id] else { return }
        node.title = title.trimmingCharacters(in: .whitespacesAndNewlines)
        node.updatedAt = clock()
        save(.updated, node)
    }

    public func setEmoji(_ id: Int64, _ emoji: String?) {
        guard let node = nodes[id] else { return }
        let e = emoji?.trimmingCharacters(in: .whitespaces)
        node.emoji = (e?.isEmpty ?? true) ? nil : e
        node.updatedAt = clock()
        save(.updated, node)
    }

    public func setNote(_ id: Int64, _ note: String?) {
        guard let node = nodes[id] else { return }
        node.note = (note?.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ?? true) ? nil : note
        node.updatedAt = clock()
        save(.updated, node)
    }

    /// The node to show after `id` is closed: the previous open sibling (its last open descendant), else the next one, else the parent.
    public func suggestFocusAfterClose(_ id: Int64) -> TrailNode? {
        guard let node = nodes[id] else { return nil }
        let siblings = children(of: node.parentId)
        if let i = siblings.firstIndex(where: { $0.id == id }) {
            if i > 0 { return lastOpenDescendantOrSelf(siblings[i - 1]) }
            if i + 1 < siblings.count { return siblings[i + 1] }
        }
        return node.parentId.flatMap { nodes[$0] }
    }

    /// Closes a node and every open node below it. They stay in the store with closedAt set, for undo.
    @discardableResult
    public func close(_ id: Int64) -> [TrailNode] {
        guard let node = nodes[id], node.isOpen else { return [] }
        let now = clock()
        let closed = [node] + descendants(of: id, includeClosed: false)
        for n in closed {
            n.closedAt = now
            n.updatedAt = now
            unindex(n)
        }
        repo.upsert(closed)
        notify(TrailChange(kind: .closed, node: node, oldParentId: nil))
        return closed
    }

    /// The most recently closed subtrees, newest first.
    public func recentlyClosed(max: Int = 20) -> [TrailNode] {
        let list = nodes.values.filter { n in
            guard !n.isOpen else { return false }
            guard let pid = n.parentId, let p = nodes[pid] else { return true }
            return p.closedAt != n.closedAt
        }
        return Array(list.sorted { ($0.closedAt ?? .zero) > ($1.closedAt ?? .zero) }.prefix(max))
    }

    /// Undo the last close: reopens the subtree exactly as it was closed.
    @discardableResult
    public func reopenLastClosed() -> TrailNode? {
        guard let root = recentlyClosed(max: 1).first else { return nil }
        return reopen(root.id)
    }

    /// Reopens a closed node, the nodes closed together with it, and any closed ancestors.
    @discardableResult
    public func reopen(_ id: Int64) -> TrailNode? {
        guard let node = nodes[id] else { return nil }
        if node.isOpen { return node }
        let stamp = node.closedAt
        var reopened = [node]
        reopened += descendants(of: id).filter { $0.closedAt == stamp }
        reopened += ancestors(of: id).filter { !$0.isOpen }
        let at = clock()
        for n in reopened {
            n.closedAt = nil
            n.updatedAt = at
            index(n)
        }
        repo.upsert(reopened)
        notify(TrailChange(kind: .reopened, node: node, oldParentId: nil))
        return node
    }

    public enum MoveError: Error { case insideItself, missingParent }

    /// Moves a node under `newParentId` at `index` among its open siblings. A node cannot be moved inside itself.
    public func move(_ id: Int64, to newParentId: Int64?, index: Int) throws {
        guard let node = nodes[id] else { return }
        if let target = newParentId {
            if target == id || ancestors(of: target).contains(where: { $0.id == id }) { throw MoveError.insideItself }
            guard nodes[target] != nil else { throw MoveError.missingParent }
        }
        let oldParent = node.parentId
        removeChild(node)
        let open = children(of: newParentId)
        let i = min(max(index, 0), open.count)
        let full = childList(newParentId)
        let position = i < open.count ? (full.firstIndex { $0 === open[i] } ?? full.count) : full.count
        node.parentId = newParentId
        node.sortKey = key(at: position, parent: newParentId)
        node.updatedAt = clock()
        insertSorted(node)
        repo.upsert([node])
        notify(TrailChange(kind: .moved, node: node, oldParentId: oldParent))
    }

    /// Where an item dragged in the sidebar lands, relative to the row under the pointer.
    public enum DropPlace: Sendable { case before, into, after }

    /// Moves a node to where it was dropped. `isExpanded` is about the target row: the gap right
    /// below an open row is the place of its first child.
    public func drop(_ id: Int64, on targetId: Int64, _ place: DropPlace, isExpanded: Bool) throws {
        guard id != targetId, let target = nodes[targetId] else { return }
        switch place {
        case .into:
            try move(id, to: targetId, index: .max)
        case .after where isExpanded && !children(of: targetId).isEmpty:
            try move(id, to: targetId, index: 0)
        case .before, .after:
            let siblings = children(of: target.parentId).filter { $0.id != id }
            guard let i = siblings.firstIndex(where: { $0.id == targetId }) else { return }
            try move(id, to: target.parentId, index: place == .after ? i + 1 : i)
        }
    }

    /// Removes a node and its whole subtree for good, leaving tombstones for other computers.
    public func delete(_ id: Int64) {
        guard let node = nodes[id] else { return }
        let doomed = [node] + descendants(of: id)
        removeChild(node)
        for n in doomed {
            unindex(n)
            nodes[n.id] = nil
            children[n.id] = nil
        }
        repo.delete(doomed.map(\.id))
        let at = clock()
        repo.addTombstones(doomed.map { Tombstone(uid: $0.uid, deletedAt: at) })
        notify(TrailChange(kind: .deleted, node: node, oldParentId: node.parentId))
    }

    /// Deletes closed subtrees closed before the cutoff.
    @discardableResult
    public func purgeClosed(before cutoff: Stamp) -> Int {
        let rootsToDelete = nodes.values.filter { n in
            guard let c = n.closedAt, c < cutoff else { return false }
            guard let pid = n.parentId, let p = nodes[pid] else { return true }
            return p.closedAt == nil || p.closedAt! >= cutoff
        }
        for r in rootsToDelete where nodes[r.id] != nil { delete(r.id) }
        return rootsToDelete.count
    }

    // MARK: sync

    /// Every node, closed ones included, in the portable form used by sync.
    public func exportForSync() -> [RemoteNode] {
        nodes.values.map { n in
            RemoteNode(uid: n.uid, parentUid: n.parentId.flatMap { nodes[$0]?.uid }, sortKey: n.sortKey, kind: n.kind,
                       title: n.title, url: n.url, emoji: n.emoji, note: n.note, faviconUrl: n.faviconUrl,
                       createdAt: n.createdAt, closedAt: n.closedAt, updatedAt: n.updatedAt)
        }
    }

    /// Merges nodes and tombstones from another computer; for each node the most recent change wins.
    /// A move that would put a node inside itself is ignored. Returns how many local nodes changed.
    @discardableResult
    public func applyRemote(_ remote: [RemoteNode], tombstones remoteTombs: [Tombstone]) -> Int {
        var byUid: [String: TrailNode] = [:]
        for n in nodes.values { byUid[n.uid] = n }
        var localTombs: [String: Tombstone] = [:]
        for t in repo.loadTombstones() { localTombs[t.uid] = t }
        var changed: [Int64: TrailNode] = [:]
        var parentOf: [(Int64, String?)] = []

        for r in remote where !r.uid.isEmpty {
            if let tomb = localTombs[r.uid], tomb.deletedAt >= r.updatedAt { continue }
            let local: TrailNode
            // Another computer's file is outside input: keep only web addresses (no file://, javascript:...).
            let remoteUrl = UrlSafety.webOrNil(r.url)
            let remoteFavicon = UrlSafety.isWeb(r.faviconUrl) ? r.faviconUrl : nil
            if let existing = byUid[r.uid] {
                if r.updatedAt <= existing.updatedAt { continue }
                if existing.url != remoteUrl { unindex(existing) }
                local = existing
            } else {
                local = TrailNode()
                local.id = nextId
                nextId += 1
                local.uid = r.uid
                local.faviconUrl = remoteFavicon
                nodes[local.id] = local
                byUid[r.uid] = local
            }
            local.kind = r.kind
            local.title = r.title
            local.url = remoteUrl
            local.emoji = r.emoji
            local.note = r.note
            local.createdAt = r.createdAt
            local.closedAt = r.closedAt
            local.sortKey = r.sortKey
            local.updatedAt = r.updatedAt
            if local.faviconUrl == nil { local.faviconUrl = remoteFavicon }
            parentOf.append((local.id, r.parentUid))
            changed[local.id] = local
        }

        for (id, parentUid) in parentOf {
            let newParent = parentUid.flatMap { byUid[$0]?.id }
            if let np = newParent, np == id || isAncestor(id, of: np) { continue } // would make a cycle: keep the local place
            nodes[id]?.parentId = newParent
        }

        var deleted: [TrailNode] = []
        var newTombs: [Tombstone] = []
        for t in remoteTombs {
            if localTombs[t.uid] == nil || localTombs[t.uid]!.deletedAt < t.deletedAt { newTombs.append(t) }
            if let n = byUid[t.uid], nodes[n.id] != nil, n.updatedAt <= t.deletedAt {
                nodes[n.id] = nil
                changed[n.id] = nil
                deleted.append(n)
            }
        }

        if changed.isEmpty && deleted.isEmpty {
            if !newTombs.isEmpty { repo.addTombstones(newTombs) }
            return 0
        }
        for o in rebuildIndexes() { changed[o.id] = o }
        repo.upsert(Array(changed.values))
        if !deleted.isEmpty { repo.delete(deleted.map(\.id)) }
        if !newTombs.isEmpty { repo.addTombstones(newTombs) }
        reloadObservers.forEach { $0() }
        return changed.count + deleted.count
    }

    /// True if `ancestorId` is above `id` in the tree.
    private func isAncestor(_ ancestorId: Int64, of id: Int64) -> Bool {
        var current = nodes[id]
        var guardCount = 0
        while let pid = current?.parentId, guardCount < 10_000 {
            if pid == ancestorId { return true }
            current = nodes[pid]
            guardCount += 1
        }
        return false
    }

    // MARK: internals

    private func newPage(_ url: String, _ title: String?) -> TrailNode {
        let n = TrailNode(); n.kind = .page; n.url = url; n.title = title ?? ""
        return n
    }

    private func insert(_ node: TrailNode, parentId: Int64?, afterId: Int64?) -> TrailNode {
        node.id = nextId
        nextId += 1
        node.uid = Self.newUid()
        node.parentId = parentId
        node.createdAt = clock()
        node.updatedAt = node.createdAt
        let siblings = childList(parentId)
        let after = afterId.flatMap { a in siblings.firstIndex { $0.id == a } }
        node.sortKey = key(at: after.map { $0 + 1 } ?? siblings.count, parent: parentId)
        nodes[node.id] = node
        insertSorted(node)
        index(node)
        save(.added, node)
        return node
    }

    /// A sort key that places a node at `position` in the full sibling list.
    private func key(at position0: Int, parent: Int64?) -> Double {
        var list = childList(parent)
        let position = min(max(position0, 0), list.count)
        if list.isEmpty { return 1 }
        if position == 0 { return list[0].sortKey - 1 }
        if position == list.count { return list[list.count - 1].sortKey + 1 }
        var lo = list[position - 1].sortKey, hi = list[position].sortKey
        if hi - lo < 1e-9 {
            rebalance(parent)
            list = childList(parent)
            lo = list[position - 1].sortKey
            hi = list[position].sortKey
        }
        return (lo + hi) / 2
    }

    private func rebalance(_ parent: Int64?) {
        let list = childList(parent)
        let now = clock()
        for (i, n) in list.enumerated() {
            n.sortKey = Double(i + 1)
            n.updatedAt = now
        }
        repo.upsert(list)
    }

    private func childList(_ parent: Int64?) -> [TrailNode] {
        guard let parent else { return roots }
        return children[parent] ?? []
    }

    private func appendChild(_ node: TrailNode) {
        if let p = node.parentId { children[p, default: []].append(node) } else { roots.append(node) }
    }

    private func removeChild(_ node: TrailNode) {
        if let p = node.parentId { children[p]?.removeAll { $0 === node } } else { roots.removeAll { $0 === node } }
    }

    private func insertSorted(_ node: TrailNode) {
        var list = childList(node.parentId)
        if let i = list.firstIndex(where: { $0.sortKey > node.sortKey }) { list.insert(node, at: i) } else { list.append(node) }
        if let p = node.parentId { children[p] = list } else { roots = list }
    }

    private static func bySortKey(_ a: TrailNode, _ b: TrailNode) -> Bool { a.sortKey < b.sortKey }

    private func lastOpenDescendantOrSelf(_ node: TrailNode) -> TrailNode {
        var current = node
        while let last = children(of: current.id).last { current = last }
        return current
    }

    private func index(_ node: TrailNode) {
        guard node.kind == .page, node.isOpen, let key = UrlNormalizer.normalize(node.url) else { return }
        urlIndex[key, default: []].insert(node.id)
    }

    private func unindex(_ node: TrailNode) {
        guard let key = UrlNormalizer.normalize(node.url) else { return }
        urlIndex[key]?.remove(node.id)
        if urlIndex[key]?.isEmpty == true { urlIndex[key] = nil }
    }

    private func save(_ kind: TrailChangeKind, _ node: TrailNode) {
        repo.upsert([node])
        notify(TrailChange(kind: kind, node: node, oldParentId: nil))
    }

    private func notify(_ change: TrailChange) { changeObservers.forEach { $0(change) } }
}

/// A repository that keeps nothing on disk. For tests.
public final class InMemoryTrailRepository: TrailRepository {
    private var rows: [Int64: TrailNode] = [:]
    private var tombs: [String: Tombstone] = [:]
    public private(set) var writeCount = 0
    public init() {}
    public func loadAll() -> [TrailNode] { rows.values.map { $0.clone() } }
    public func upsert(_ nodes: [TrailNode]) { for n in nodes { rows[n.id] = n.clone(); writeCount += 1 } }
    public func delete(_ ids: [Int64]) { for id in ids { rows[id] = nil } }
    public func loadTombstones() -> [Tombstone] { Array(tombs.values) }
    public func addTombstones(_ t: [Tombstone]) { for x in t { tombs[x.uid] = x } }
}

/// One search hit: the node and the titles of its ancestors, for a breadcrumb.
public struct TrailSearchResult {
    public let node: TrailNode
    public let path: [String]
    public let isClosed: Bool
}

/// Finds pages, farejadas and folders by title or address; accents and case are ignored and every word must appear.
public enum TrailSearch {
    public static func search(_ store: TrailStore, _ query: String, max: Int = 50, includeClosed: Bool = true) -> [TrailSearchResult] {
        let words = TextFold.fold(query).split(separator: " ").map(String.init)
        guard !words.isEmpty else { return [] }
        var hits: [(TrailNode, Int)] = []
        for node in store.all {
            if !node.isOpen && (!includeClosed || node.kind != .page) { continue }
            let title = TextFold.fold(node.displayTitle)
            let url = TextFold.fold(stripScheme(node.url))
            var score = 0
            var allMatch = true
            for w in words {
                if title.hasPrefix(w) || title.contains(" " + w) { score += 4 }
                else if title.contains(w) { score += 3 }
                else if url.hasPrefix(w) || url.hasPrefix("www." + w) { score += 2 }
                else if url.contains(w) { score += 1 }
                else { allMatch = false; break }
            }
            guard allMatch else { continue }
            if node.isOpen { score += 10 }
            if node.kind != .page { score += 1 }
            hits.append((node, score))
        }
        return hits.sorted { a, b in
            if a.1 != b.1 { return a.1 > b.1 }
            return (a.0.lastVisitedAt ?? a.0.createdAt) > (b.0.lastVisitedAt ?? b.0.createdAt)
        }.prefix(max).map { h in
            TrailSearchResult(node: h.0, path: store.ancestors(of: h.0.id).reversed().map(\.displayTitle), isClosed: !h.0.isOpen)
        }
    }

    private static func stripScheme(_ url: String?) -> String {
        guard let url, !url.isEmpty else { return "" }
        if let r = url.range(of: "://") { return String(url[r.upperBound...]) }
        return url
    }
}
