import XCTest
@testable import DogCore

final class SyncTests: XCTestCase {
    var folder: URL!

    override func setUp() {
        folder = FileManager.default.temporaryDirectory.appendingPathComponent("dogsync-" + UUID().uuidString)
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
    }

    override func tearDown() { try? FileManager.default.removeItem(at: folder) }

    /// A file shaped exactly like the one the Windows version writes (System.Text.Json, web defaults).
    static let windowsFile = """
    {"format":"dogbrowser-sync/1","deviceId":"pc1","deviceName":"DESKTOP-PAULO","writtenAt":"2026-12-16T15:00:00.1234567+00:00",
     "nodes":[
      {"uid":"aaaa","sortKey":1,"kind":"trailhead","title":"Trabalho","createdAt":"2026-12-16T14:00:00+00:00","updatedAt":"2026-12-16T14:00:00+00:00"},
      {"uid":"bbbb","parentUid":"aaaa","sortKey":1.5,"kind":"page","title":"Exemplo","url":"https://example.com/","faviconUrl":"https://example.com/favicon.ico","createdAt":"2026-12-16T14:01:00+00:00","updatedAt":"2026-12-16T14:01:00.0000001+00:00"},
      {"uid":"cccc","parentUid":"bbbb","sortKey":1,"kind":"page","title":"Fechada","url":"https://closed.example/","createdAt":"2026-12-16T14:02:00+00:00","closedAt":"2026-12-16T14:03:00+00:00","updatedAt":"2026-12-16T14:03:00+00:00"}
     ],
     "tombstones":[{"uid":"dead","deletedAt":"2026-12-16T13:00:00+00:00"}],
     "siteRules":[{"domain":"example.com","linksInPlace":true,"adblockPaused":false,"popupPolicy":"alwaysPage","updatedAt":"2026-12-16T14:00:00+00:00"}],
     "settings":[{"key":"appearance.accent","value":"oceano","updatedAt":"2026-12-16T14:00:00+00:00"},
                 {"key":"sync.folder","value":"G:\\\\Meu Drive","updatedAt":"2026-12-16T14:00:00+00:00"}]}
    """

    struct Device {
        let db: SqliteStore
        let trails: TrailStore
        let sites: SiteRuleSet
        let sync: FolderSync
    }

    func device(_ id: String) -> Device {
        let db = SqliteStore.inMemory()
        let trails = TrailStore(repo: db)
        let sites = SiteRuleSet(userRules: db.loadSiteRules())
        return Device(db: db, trails: trails, sites: sites, sync: FolderSync(folder: folder, deviceId: id, deviceName: id, trails: trails, sites: sites, db: db))
    }

    func testReadsTheWindowsFile() throws {
        try Data(Self.windowsFile.utf8).write(to: folder.appendingPathComponent("dog-pc1.json"))
        let mac = device("mac1")
        let result = mac.sync.pull()
        XCTAssertEqual(result.devices, 1)
        XCTAssertEqual(result.merged, 3)
        XCTAssertEqual(result.siteRules, 1)
        XCTAssertEqual(result.settings, 1, "sync.folder is per computer and must not be copied")
        let head = mac.trails.all.first { $0.kind == .trailhead }!
        XCTAssertEqual(head.title, "Trabalho")
        let page = mac.trails.children(of: head.id).first!
        XCTAssertEqual(page.url, "https://example.com/")
        XCTAssertEqual(page.updatedAt.iso, "2026-12-16T14:01:00.0000001+00:00")
        XCTAssertEqual(mac.trails.children(of: page.id, includeClosed: true).first?.isOpen, false)
        XCTAssertEqual(mac.sites.rule(for: "https://example.com/x").popupPolicy, .alwaysPage)
        XCTAssertEqual(mac.db.getSetting("appearance.accent"), "oceano")
        XCTAssertNil(mac.db.getSetting("sync.folder"))
        XCTAssertEqual(mac.db.loadSiteRules().count, 1, "merged rules are saved")
    }

    func testWritesWhatWindowsReads() throws {
        let mac = device("mac1")
        let head = mac.trails.createTrailhead(title: "Viagem")
        _ = mac.trails.addChildPage(parentId: head.id, url: "https://example.com", title: "Ex")
        mac.db.setSetting("appearance.theme", "dark")
        mac.db.setSetting("sync.deviceId", "mac1")
        try mac.sync.push()
        let data = try Data(contentsOf: folder.appendingPathComponent("dog-mac1.json"))
        let json = try JSONSerialization.jsonObject(with: data) as! [String: Any]
        XCTAssertEqual(json["format"] as? String, "dogbrowser-sync/1")
        XCTAssertEqual(json["deviceId"] as? String, "mac1")
        let nodes = json["nodes"] as! [[String: Any]]
        XCTAssertEqual(Set(nodes.compactMap { $0["kind"] as? String }), ["trailhead", "page"])
        let page = nodes.first { $0["kind"] as? String == "page" }!
        XCTAssertNotNil(page["parentUid"] as? String)
        XCTAssertNil(page["closedAt"], "nulls are left out, like on Windows")
        XCTAssertTrue((page["updatedAt"] as! String).hasSuffix("+00:00"))
        let settings = json["settings"] as! [[String: Any]]
        XCTAssertEqual(settings.map { $0["key"] as! String }, ["appearance.theme"])
    }

    func testTwoComputersConverge() throws {
        let a = device("a"), b = device("b")
        let head = a.trails.createTrailhead(title: "Compras")
        let p = a.trails.addChildPage(parentId: head.id, url: "https://loja.example")
        try a.sync.push()
        XCTAssertEqual(b.sync.pull().merged, 2)
        let bp = b.trails.all.first { $0.uid == p.uid }!
        b.trails.rename(bp.id, "Loja")
        try b.sync.push()
        XCTAssertEqual(a.sync.pull().merged, 1)
        XCTAssertEqual(a.trails.get(p.id)?.title, "Loja")
        // Nothing new: a second pull changes nothing (timestamps round-trip exactly).
        try a.sync.push()
        XCTAssertEqual(b.sync.pull().merged, 0)
        XCTAssertEqual(a.sync.pull().merged, 0)
        // A delete travels as a tombstone.
        a.trails.delete(p.id)
        try a.sync.push()
        XCTAssertEqual(b.sync.pull().merged, 1)
        XCTAssertNil(b.trails.all.first { $0.uid == p.uid })
    }

    func testIgnoresBrokenAndFutureFiles() throws {
        try Data("{ not json".utf8).write(to: folder.appendingPathComponent("dog-broken.json"))
        try Data(#"{"format":"dogbrowser-sync/99","deviceId":"future"}"#.utf8).write(to: folder.appendingPathComponent("dog-future.json"))
        try Data("{}".utf8).write(to: folder.appendingPathComponent("notes.json"))
        let r = device("a").sync.pull()
        XCTAssertEqual(r.devices, 0)
        XCTAssertEqual(r.unreadable, 2)
    }

    func testDetectsGoogleDriveOnMac() throws {
        let home = folder.appendingPathComponent("home")
        XCTAssertNil(FolderSync.detectGoogleDriveFolder(home: home))
        let drive = home.appendingPathComponent("Library/CloudStorage/GoogleDrive-paulo@example.com/Meu Drive")
        try FileManager.default.createDirectory(at: drive, withIntermediateDirectories: true)
        XCTAssertEqual(FolderSync.detectGoogleDriveFolder(home: home)?.lastPathComponent, "DogBrowser")
        XCTAssertEqual(FolderSync.detectGoogleDriveFolder(home: home)?.deletingLastPathComponent().lastPathComponent, "Meu Drive")
    }
}
