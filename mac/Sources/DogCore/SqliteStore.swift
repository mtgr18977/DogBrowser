import Foundation
import SQLite3

/// A setting value and when it last changed.
public struct SyncedSetting: Codable, Equatable, Sendable {
    public var key: String
    public var value: String
    public var updatedAt: Stamp
    public init(key: String, value: String, updatedAt: Stamp) { self.key = key; self.value = value; self.updatedAt = updatedAt }
}

/// Per-window UI state that is not part of the shared tree.
public struct WindowState: Equatable {
    public var windowId: Int
    public var expandedNodeIds: Set<Int64>
    public var currentNodeId: Int64?
    public init(windowId: Int, expandedNodeIds: Set<Int64>, currentNodeId: Int64?) {
        self.windowId = windowId; self.expandedNodeIds = expandedNodeIds; self.currentNodeId = currentNodeId
    }
}

/// Where the tree is saved. Every change is written immediately.
public protocol TrailRepository: AnyObject {
    func loadAll() -> [TrailNode]
    func upsert(_ nodes: [TrailNode])
    func delete(_ ids: [Int64])
    func loadTombstones() -> [Tombstone]
    func addTombstones(_ tombstones: [Tombstone])
}

public struct HistoryEntry: Identifiable, Equatable {
    public let id: Int64
    public let url: String
    public let title: String
    public let visitedAt: Stamp
    public let visitCount: Int
}

public enum SqliteError: Error, CustomStringConvertible {
    case failed(String)
    public var description: String { if case .failed(let m) = self { return m }; return "" }
}

private let SQLITE_TRANSIENT = unsafeBitCast(-1, to: sqlite3_destructor_type.self)

/// SQLite storage with the same schema (version 3) as the Windows version, so a profile's
/// dog.db reads the same on both systems. One file per profile, WAL mode.
public final class SqliteStore: TrailRepository {
    public static let schemaVersion = 3

    /// A setting was written (its key). Lets a linked .conf file follow changes.
    public var settingWritten: ((String) -> Void)?

    private var db: OpaquePointer?

    public init(path: String) throws {
        if path != ":memory:" {
            try? FileManager.default.createDirectory(atPath: (path as NSString).deletingLastPathComponent, withIntermediateDirectories: true)
        }
        guard sqlite3_open_v2(path, &db, SQLITE_OPEN_READWRITE | SQLITE_OPEN_CREATE | SQLITE_OPEN_FULLMUTEX, nil) == SQLITE_OK else {
            let msg = db.map { String(cString: sqlite3_errmsg($0)) } ?? "open failed"
            sqlite3_close(db)
            throw SqliteError.failed(msg)
        }
        try exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=OFF;")
        try migrate()
    }

    public static func inMemory() -> SqliteStore { try! SqliteStore(path: ":memory:") }

    /// For a private window: only in memory, starting with the settings and site rules of `source`.
    /// It neither syncs nor updates Dog, so it leaves those settings out.
    public static func privateCopy(of source: SqliteStore) -> SqliteStore {
        let store = inMemory()
        for s in source.loadSettings() where !["sync.", "conf.", "update."].contains(where: s.key.hasPrefix) {
            store.setSetting(s.key, s.value)
        }
        for rule in source.loadSiteRules() { store.saveSiteRule(rule) }
        return store
    }

    deinit { sqlite3_close(db) }

    private func migrate() throws {
        let version = Int(scalarInt("PRAGMA user_version") ?? 0)
        if version >= Self.schemaVersion { return }
        if version < 1 {
            try exec("""
            CREATE TABLE IF NOT EXISTS nodes (
                id INTEGER PRIMARY KEY,
                parent_id INTEGER NULL,
                sort_key REAL NOT NULL,
                kind INTEGER NOT NULL,
                title TEXT NOT NULL DEFAULT '',
                url TEXT NULL,
                favicon TEXT NULL,
                emoji TEXT NULL,
                note TEXT NULL,
                created_at TEXT NOT NULL,
                last_visited_at TEXT NULL,
                closed_at TEXT NULL,
                scroll_y REAL NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS ix_nodes_parent ON nodes(parent_id, sort_key);
            CREATE TABLE IF NOT EXISTS window_state (
                window_id INTEGER NOT NULL,
                node_id INTEGER NOT NULL,
                expanded INTEGER NOT NULL DEFAULT 0,
                is_current INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (window_id, node_id)
            );
            CREATE TABLE IF NOT EXISTS site_rules (
                domain TEXT PRIMARY KEY COLLATE NOCASE,
                links_in_place INTEGER NOT NULL DEFAULT 0,
                adblock_paused INTEGER NOT NULL DEFAULT 0,
                popup_policy INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS settings (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
            """)
        }
        if version < 2 {
            try exec("""
            ALTER TABLE nodes ADD COLUMN uid TEXT NULL;
            ALTER TABLE nodes ADD COLUMN updated_at TEXT NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS ix_nodes_uid ON nodes(uid);
            ALTER TABLE site_rules ADD COLUMN updated_at TEXT NULL;
            ALTER TABLE settings ADD COLUMN updated_at TEXT NULL;
            CREATE TABLE IF NOT EXISTS tombstones (
                uid TEXT PRIMARY KEY,
                deleted_at TEXT NOT NULL
            );
            """)
        }
        if version < 3 {
            try exec("""
            CREATE TABLE IF NOT EXISTS history (
                id INTEGER PRIMARY KEY,
                url TEXT NOT NULL,
                title TEXT NOT NULL DEFAULT '',
                visited_at TEXT NOT NULL,
                visit_count INTEGER NOT NULL DEFAULT 1
            );
            CREATE INDEX IF NOT EXISTS ix_history_visited ON history(visited_at);
            CREATE INDEX IF NOT EXISTS ix_history_url ON history(url);
            CREATE TABLE IF NOT EXISTS downloads (
                id INTEGER PRIMARY KEY,
                url TEXT NOT NULL,
                path TEXT NOT NULL,
                total_bytes INTEGER NOT NULL DEFAULT 0,
                received_bytes INTEGER NOT NULL DEFAULT 0,
                state INTEGER NOT NULL,
                started_at TEXT NOT NULL,
                error TEXT NULL
            );
            """)
        }
        try exec("PRAGMA user_version = \(Self.schemaVersion)")
    }

    // MARK: nodes

    public func loadAll() -> [TrailNode] {
        var list: [TrailNode] = []
        query("SELECT id, parent_id, sort_key, kind, title, url, favicon, emoji, note, created_at, last_visited_at, closed_at, scroll_y, uid, updated_at FROM nodes") { r in
            let n = TrailNode()
            n.id = r.int(0)
            n.parentId = r.isNull(1) ? nil : r.int(1)
            n.sortKey = r.double(2)
            n.kind = NodeKind(rawValue: Int(r.int(3))) ?? .page
            n.title = r.text(4) ?? ""
            n.url = r.text(5)
            n.faviconUrl = r.text(6)
            n.emoji = r.text(7)
            n.note = r.text(8)
            n.createdAt = r.stamp(9) ?? .zero
            n.lastVisitedAt = r.stamp(10)
            n.closedAt = r.stamp(11)
            n.scrollY = r.double(12)
            n.uid = r.text(13) ?? ""
            n.updatedAt = r.stamp(14) ?? .zero
            list.append(n)
        }
        return list
    }

    public func upsert(_ nodes: [TrailNode]) {
        transaction {
            let sql = """
            INSERT INTO nodes (id, parent_id, sort_key, kind, title, url, favicon, emoji, note, created_at, last_visited_at, closed_at, scroll_y, uid, updated_at)
            VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10, ?11, ?12, ?13, ?14, ?15)
            ON CONFLICT(id) DO UPDATE SET
                parent_id=excluded.parent_id, sort_key=excluded.sort_key, kind=excluded.kind, title=excluded.title,
                url=excluded.url, favicon=excluded.favicon, emoji=excluded.emoji, note=excluded.note,
                last_visited_at=excluded.last_visited_at, closed_at=excluded.closed_at, scroll_y=excluded.scroll_y,
                created_at=excluded.created_at, uid=excluded.uid, updated_at=excluded.updated_at
            """
            for n in nodes {
                run(sql, [n.id, n.parentId, n.sortKey, Int64(n.kind.rawValue), n.title, n.url, n.faviconUrl, n.emoji, n.note,
                          n.createdAt.iso, n.lastVisitedAt?.iso, n.closedAt?.iso, n.scrollY,
                          n.uid.isEmpty ? nil : n.uid, n.updatedAt.isZero ? nil : n.updatedAt.iso])
            }
        }
    }

    public func delete(_ ids: [Int64]) {
        transaction {
            for id in ids {
                run("DELETE FROM nodes WHERE id = ?1", [id])
                run("DELETE FROM window_state WHERE node_id = ?1", [id])
            }
        }
    }

    public func loadTombstones() -> [Tombstone] {
        var list: [Tombstone] = []
        query("SELECT uid, deleted_at FROM tombstones") { r in
            if let uid = r.text(0), let at = r.stamp(1) { list.append(Tombstone(uid: uid, deletedAt: at)) }
        }
        return list
    }

    public func addTombstones(_ tombstones: [Tombstone]) {
        transaction {
            for t in tombstones where !t.uid.isEmpty {
                run("""
                INSERT INTO tombstones (uid, deleted_at) VALUES (?1, ?2)
                ON CONFLICT(uid) DO UPDATE SET deleted_at = MAX(deleted_at, excluded.deleted_at)
                """, [t.uid, t.deletedAt.iso])
            }
        }
    }

    /// Forgets tombstones older than the cutoff; every computer has seen them by then.
    public func purgeTombstones(before cutoff: Stamp) {
        run("DELETE FROM tombstones WHERE deleted_at < ?1", [cutoff.iso])
    }

    // MARK: window state

    public func loadWindowState(_ windowId: Int) -> WindowState {
        var expanded = Set<Int64>()
        var current: Int64?
        query("SELECT node_id, expanded, is_current FROM window_state WHERE window_id = ?1", [Int64(windowId)]) { r in
            if r.int(1) != 0 { expanded.insert(r.int(0)) }
            if r.int(2) != 0 { current = r.int(0) }
        }
        return WindowState(windowId: windowId, expandedNodeIds: expanded, currentNodeId: current)
    }

    public func saveWindowState(_ state: WindowState) {
        transaction {
            run("DELETE FROM window_state WHERE window_id = ?1", [Int64(state.windowId)])
            var ids = state.expandedNodeIds
            if let cur = state.currentNodeId { ids.insert(cur) }
            for id in ids {
                run("INSERT INTO window_state (window_id, node_id, expanded, is_current) VALUES (?1, ?2, ?3, ?4)",
                    [Int64(state.windowId), id, state.expandedNodeIds.contains(id) ? 1 : 0, id == state.currentNodeId ? 1 : 0])
            }
        }
    }

    // MARK: site rules

    public func loadSiteRules() -> [SiteRule] {
        var list: [SiteRule] = []
        query("SELECT domain, links_in_place, adblock_paused, popup_policy, updated_at FROM site_rules") { r in
            list.append(SiteRule(domain: r.text(0) ?? "", linksInPlace: r.int(1) != 0, adblockPaused: r.int(2) != 0,
                                 popupPolicy: PopupPolicy(rawValue: Int(r.int(3))) ?? .auto, updatedAt: r.stamp(4) ?? .zero))
        }
        return list
    }

    public func saveSiteRule(_ rule: SiteRule) {
        run("""
        INSERT INTO site_rules (domain, links_in_place, adblock_paused, popup_policy, updated_at) VALUES (?1, ?2, ?3, ?4, ?5)
        ON CONFLICT(domain) DO UPDATE SET links_in_place=excluded.links_in_place, adblock_paused=excluded.adblock_paused,
            popup_policy=excluded.popup_policy, updated_at=excluded.updated_at
        """, [rule.domain, rule.linksInPlace ? 1 : 0, rule.adblockPaused ? 1 : 0, Int64(rule.popupPolicy.rawValue),
              rule.updatedAt.isZero ? nil : rule.updatedAt.iso])
    }

    // MARK: settings

    public func getSetting(_ key: String) -> String? {
        var value: String?
        query("SELECT value FROM settings WHERE key = ?1", [key]) { r in value = r.text(0) }
        return value
    }

    public func setSetting(_ key: String, _ value: String, updatedAt: Stamp? = nil) {
        run("""
        INSERT INTO settings (key, value, updated_at) VALUES (?1, ?2, ?3)
        ON CONFLICT(key) DO UPDATE SET value = excluded.value, updated_at = excluded.updated_at
        """, [key, value, (updatedAt ?? .now()).iso])
        settingWritten?(key)
    }

    /// All settings with when they last changed, for sync.
    public func loadSettings() -> [SyncedSetting] {
        var list: [SyncedSetting] = []
        query("SELECT key, value, updated_at FROM settings") { r in
            list.append(SyncedSetting(key: r.text(0) ?? "", value: r.text(1) ?? "", updatedAt: r.stamp(2) ?? .zero))
        }
        return list
    }

    // MARK: history (local only, like Windows)

    /// Records a visit; a visit to the same address within 30 minutes only bumps the count.
    public func addVisit(url: String, title: String, at: Stamp = .now()) {
        var lastId: Int64?
        var lastAt: Stamp?
        query("SELECT id, visited_at FROM history WHERE url = ?1 ORDER BY visited_at DESC LIMIT 1", [url]) { r in
            lastId = r.int(0)
            lastAt = r.stamp(1)
        }
        if let lastId, let lastAt, at.ticks - lastAt.ticks < 30 * 60 * Stamp.ticksPerSecond {
            run("UPDATE history SET visit_count = visit_count + 1, title = CASE WHEN ?2 = '' THEN title ELSE ?2 END, visited_at = ?3 WHERE id = ?1",
                [lastId, title, at.iso])
        } else {
            run("INSERT INTO history (url, title, visited_at) VALUES (?1, ?2, ?3)", [url, title, at.iso])
        }
    }

    public func updateHistoryTitle(url: String, title: String) {
        guard !title.isEmpty else { return }
        run("UPDATE history SET title = ?2 WHERE id = (SELECT id FROM history WHERE url = ?1 ORDER BY visited_at DESC LIMIT 1)", [url, title])
    }

    public func recentHistory(limit: Int = 500, matching text: String = "") -> [HistoryEntry] {
        var list: [HistoryEntry] = []
        let like = "%" + text.replacingOccurrences(of: "%", with: "") + "%"
        query("SELECT id, url, title, visited_at, visit_count FROM history WHERE (?1 = '%%' OR url LIKE ?1 OR title LIKE ?1) ORDER BY visited_at DESC LIMIT ?2",
              [like, Int64(limit)]) { r in
            list.append(HistoryEntry(id: r.int(0), url: r.text(1) ?? "", title: r.text(2) ?? "", visitedAt: r.stamp(3) ?? .zero, visitCount: Int(r.int(4))))
        }
        return list
    }

    public func purgeHistory(before cutoff: Stamp) {
        run("DELETE FROM history WHERE visited_at < ?1", [cutoff.iso])
    }

    public func clearHistory() { run("DELETE FROM history", []) }

    // MARK: downloads (local only)

    public func addDownload(url: String, path: String, totalBytes: Int64, at: Stamp = .now()) -> DownloadRecord {
        run("INSERT INTO downloads (url, path, total_bytes, state, started_at) VALUES (?1, ?2, ?3, 0, ?4)", [url, path, totalBytes, at.iso])
        return DownloadRecord(id: sqlite3_last_insert_rowid(db), url: url, path: path, totalBytes: totalBytes, receivedBytes: 0, state: .inProgress)
    }

    public func updateDownload(_ d: DownloadRecord) {
        run("UPDATE downloads SET path = ?2, received_bytes = ?3, total_bytes = ?4, state = ?5, error = ?6 WHERE id = ?1",
            [d.id, d.path, d.receivedBytes, d.totalBytes, d.state.rawValue, d.error])
    }

    /// Newest first.
    public func loadDownloads(limit: Int = 200) -> [DownloadRecord] {
        var list: [DownloadRecord] = []
        query("SELECT id, url, path, total_bytes, received_bytes, state, error FROM downloads ORDER BY id DESC LIMIT ?1", [limit]) { r in
            list.append(DownloadRecord(id: r.int(0), url: r.text(1) ?? "", path: r.text(2) ?? "", totalBytes: r.int(3), receivedBytes: r.int(4),
                                       state: DownloadState(rawValue: Int(r.int(5))) ?? .interrupted, error: r.text(6)))
        }
        return list
    }

    /// Takes one entry off the list. The file stays where it is.
    public func deleteDownload(_ id: Int64) { run("DELETE FROM downloads WHERE id = ?1", [id]) }

    /// Takes everything that is not downloading off the list. The files stay where they are.
    public func clearFinishedDownloads() { run("DELETE FROM downloads WHERE state NOT IN (0, 1)", []) }

    /// At start: what was downloading when Dog closed did not finish.
    public func interruptUnfinishedDownloads() {
        run("UPDATE downloads SET state = 3, error = COALESCE(error, 'O Dog foi fechado durante o download.') WHERE state IN (0, 1)", [])
    }

    // MARK: plumbing

    final class Row {
        let stmt: OpaquePointer
        init(_ s: OpaquePointer) { stmt = s }
        func isNull(_ i: Int32) -> Bool { sqlite3_column_type(stmt, i) == SQLITE_NULL }
        func int(_ i: Int32) -> Int64 { sqlite3_column_int64(stmt, i) }
        func double(_ i: Int32) -> Double { sqlite3_column_double(stmt, i) }
        func text(_ i: Int32) -> String? {
            guard !isNull(i), let p = sqlite3_column_text(stmt, i) else { return nil }
            return String(cString: p)
        }
        func stamp(_ i: Int32) -> Stamp? { text(i).flatMap(Stamp.parse) }
    }

    private func prepare(_ sql: String, _ args: [Any?]) -> OpaquePointer? {
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK else {
            NSLog("SQLite prepare failed: %@ (%@)", String(cString: sqlite3_errmsg(db)), sql)
            return nil
        }
        for (i, arg) in args.enumerated() {
            let idx = Int32(i + 1)
            switch arg {
            case nil: sqlite3_bind_null(stmt, idx)
            case let v as Int64: sqlite3_bind_int64(stmt, idx, v)
            case let v as Int: sqlite3_bind_int64(stmt, idx, Int64(v))
            case let v as Double: sqlite3_bind_double(stmt, idx, v)
            case let v as String: sqlite3_bind_text(stmt, idx, v, -1, SQLITE_TRANSIENT)
            case let v?: sqlite3_bind_text(stmt, idx, "\(v)", -1, SQLITE_TRANSIENT)
            }
        }
        return stmt
    }

    @discardableResult
    private func run(_ sql: String, _ args: [Any?]) -> Bool {
        guard let stmt = prepare(sql, args) else { return false }
        defer { sqlite3_finalize(stmt) }
        let rc = sqlite3_step(stmt)
        if rc != SQLITE_DONE && rc != SQLITE_ROW {
            NSLog("SQLite step failed: %@", String(cString: sqlite3_errmsg(db)))
            return false
        }
        return true
    }

    private func query(_ sql: String, _ args: [Any?] = [], _ each: (Row) -> Void) {
        guard let stmt = prepare(sql, args) else { return }
        defer { sqlite3_finalize(stmt) }
        let row = Row(stmt)
        while sqlite3_step(stmt) == SQLITE_ROW { each(row) }
    }

    private func scalarInt(_ sql: String) -> Int64? {
        var v: Int64?
        query(sql) { r in v = r.int(0) }
        return v
    }

    private func exec(_ sql: String) throws {
        var err: UnsafeMutablePointer<CChar>?
        if sqlite3_exec(db, sql, nil, nil, &err) != SQLITE_OK {
            let msg = err.map { String(cString: $0) } ?? "exec failed"
            sqlite3_free(err)
            throw SqliteError.failed(msg)
        }
    }

    private var inTransaction = false

    private func transaction(_ body: () -> Void) {
        if inTransaction { body(); return }
        inTransaction = true
        sqlite3_exec(db, "BEGIN", nil, nil, nil)
        body()
        sqlite3_exec(db, "COMMIT", nil, nil, nil)
        inTransaction = false
    }
}
