import XCTest
@testable import DogCore

final class TrailStoreTests: XCTestCase {
    var tick: Int64 = 0
    func clock() -> Stamp { tick += 10_000_000; return Stamp(ticks: Stamp.parse("2026-12-16T00:00:00Z")!.ticks + tick) }

    func makeStore(_ repo: TrailRepository = InMemoryTrailRepository()) -> TrailStore { TrailStore(repo: repo, clock: { [unowned self] in self.clock() }) }

    func testPagesGrowUnderTheirSource() {
        let s = makeStore()
        let head = s.ensureTrailhead()
        XCTAssertEqual(head.title, "Minha farejada")
        let a = s.addChildPage(parentId: head.id, url: "https://a.com")
        let b = s.addChildPage(parentId: a.id, url: "https://b.com")
        let c = s.addSiblingPage(siblingId: b.id, url: "https://c.com")
        XCTAssertEqual(s.children(of: a.id).map(\.url), ["https://b.com", "https://c.com"])
        XCTAssertEqual(s.openPagesInTreeOrder().map(\.id), [a.id, b.id, c.id])
        XCTAssertEqual(s.trailhead(of: c.id)?.id, head.id)
        XCTAssertEqual(s.parentPage(of: b.id)?.id, a.id)
    }

    func testCloseAndReopenTheWholeSubtree() {
        let s = makeStore()
        let head = s.ensureTrailhead()
        let a = s.addChildPage(parentId: head.id, url: "https://a.com")
        let b = s.addChildPage(parentId: a.id, url: "https://b.com")
        XCTAssertEqual(s.close(a.id).count, 2)
        XCTAssertFalse(b.isOpen)
        XCTAssertNil(s.findOpenPage(byUrl: "https://b.com"))
        XCTAssertEqual(s.reopenLastClosed()?.id, a.id)
        XCTAssertTrue(b.isOpen)
        XCTAssertEqual(s.findOpenPage(byUrl: "http://www.b.com/")?.id, b.id)
    }

    func testFocusAfterClosePicksThePreviousRow() {
        let s = makeStore()
        let head = s.ensureTrailhead()
        let a = s.addChildPage(parentId: head.id, url: "https://a.com")
        let a1 = s.addChildPage(parentId: a.id, url: "https://a1.com")
        let b = s.addChildPage(parentId: head.id, url: "https://b.com")
        XCTAssertEqual(s.suggestFocusAfterClose(b.id)?.id, a1.id)
        XCTAssertEqual(s.suggestFocusAfterClose(a.id)?.id, b.id)
    }

    func testMoveRejectsCycles() throws {
        let s = makeStore()
        let head = s.ensureTrailhead()
        let a = s.addChildPage(parentId: head.id, url: "https://a.com")
        let b = s.addChildPage(parentId: a.id, url: "https://b.com")
        XCTAssertThrowsError(try s.move(a.id, to: b.id, index: 0))
        try s.move(b.id, to: head.id, index: 0)
        XCTAssertEqual(s.children(of: head.id).map(\.id), [b.id, a.id])
    }

    func testPersistsInSqliteWithTheWindowsSchema() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let path = dir.appendingPathComponent("dog.db").path
        var ids: [Int64] = []
        do {
            let db = try SqliteStore(path: path)
            let s = makeStore(db)
            let head = s.createTrailhead(title: "Médico")
            let p = s.addChildPage(parentId: head.id, url: "https://exemplo.com", title: "Exemplo")
            s.setEmoji(p.id, "🐶")
            ids = [head.id, p.id]
            db.setSetting("appearance.accent", "floresta")
            db.saveWindowState(WindowState(windowId: 1, expandedNodeIds: [head.id], currentNodeId: p.id))
        }
        let db = try SqliteStore(path: path)
        let s = TrailStore(repo: db)
        XCTAssertEqual(s.get(ids[1])?.displayTitle, "🐶 Exemplo")
        XCTAssertEqual(s.get(ids[1])?.parentId, ids[0])
        XCTAssertEqual(s.get(ids[0])?.uid.count, 32)
        XCTAssertEqual(db.getSetting("appearance.accent"), "floresta")
        XCTAssertEqual(db.loadWindowState(1), WindowState(windowId: 1, expandedNodeIds: [ids[0]], currentNodeId: ids[1]))
        try? FileManager.default.removeItem(at: dir)
    }

    func testSearchIgnoresAccentsAndCase() {
        let s = makeStore()
        let head = s.createTrailhead(title: "Saúde")
        _ = s.addChildPage(parentId: head.id, url: "https://medico.example", title: "Consulta Médica")
        XCTAssertEqual(TrailSearch.search(s, "medica").first?.node.title, "Consulta Médica")
        XCTAssertEqual(TrailSearch.search(s, "SAUDE").first?.node.title, "Saúde")
        XCTAssertTrue(TrailSearch.search(s, "inexistente").isEmpty)
    }

    func testHistoryBumpsRecentVisits() throws {
        let db = SqliteStore.inMemory()
        let t0 = Stamp.parse("2026-12-16T10:00:00Z")!
        db.addVisit(url: "https://a.com/", title: "A", at: t0)
        db.addVisit(url: "https://a.com/", title: "", at: t0.adding(seconds: 60))
        db.addVisit(url: "https://a.com/", title: "A2", at: t0.adding(seconds: 3600))
        let h = db.recentHistory()
        XCTAssertEqual(h.count, 2)
        XCTAssertEqual(h.last?.visitCount, 2)
        XCTAssertEqual(h.last?.title, "A")
        XCTAssertEqual(db.recentHistory(matching: "A2").count, 1)
    }

    func testDropPlacesItemsLikeTheOtherSystems() throws {
        let store = TrailStore(repo: InMemoryTrailRepository())
        let head = store.createTrailhead(title: "H")
        let ids = ["a", "b", "c"].map { store.addChildPage(parentId: head.id, url: "https://\($0).com", title: $0).id }
        func titles(_ parent: Int64) -> [String] { store.children(of: parent).map(\.title) }

        try store.drop(ids[0], on: ids[2], .after, isExpanded: false)
        XCTAssertEqual(titles(head.id), ["b", "c", "a"])
        try store.drop(ids[0], on: ids[1], .before, isExpanded: false)
        XCTAssertEqual(titles(head.id), ["a", "b", "c"])
        try store.drop(ids[2], on: ids[0], .into, isExpanded: false)
        try store.drop(ids[1], on: ids[0], .after, isExpanded: true)
        XCTAssertEqual(titles(head.id), ["a"])
        XCTAssertEqual(titles(ids[0]), ["b", "c"], "the gap below an open row is its first child's place")

        XCTAssertThrowsError(try store.drop(head.id, on: ids[1], .into, isExpanded: false))
        try store.drop(ids[0], on: ids[0], .into, isExpanded: true)
        XCTAssertEqual(titles(head.id), ["a"])
    }

    func testAPrivateStoreTakesTheSettingsAndNothingElse() {
        let normal = SqliteStore.inMemory()
        for key in ["appearance.theme", "sync.folder", "sync.deviceId", "conf.path", "update.auto"] { normal.setSetting(key, "dark") }
        normal.saveSiteRule(SiteRule(domain: "example.com", linksInPlace: false, adblockPaused: true, popupPolicy: .auto))
        normal.addVisit(url: "https://example.com/", title: "")
        TrailStore(repo: normal).ensureTrailhead()

        let store = SqliteStore.privateCopy(of: normal)
        XCTAssertEqual(store.loadSettings().map(\.key), ["appearance.theme"])
        XCTAssertEqual(store.loadSiteRules().map(\.adblockPaused), [true])
        XCTAssertTrue(store.recentHistory().isEmpty && store.loadAll().isEmpty)
        store.setSetting("appearance.theme", "light")
        XCTAssertEqual(normal.getSetting("appearance.theme"), "dark")
    }
}
