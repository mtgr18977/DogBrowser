import XCTest
@testable import DogCore

final class ProfilesAndConfLinkTests: XCTestCase {
    private var folder: URL!

    override func setUpWithError() throws {
        folder = FileManager.default.temporaryDirectory.appendingPathComponent("dog-profiles-" + UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
    }

    override func tearDown() { try? FileManager.default.removeItem(at: folder) }

    // MARK: profiles

    func testCreateRenameAndDelete() throws {
        let registry = ProfileRegistry(root: folder)
        XCTAssertEqual(registry.all.map(\.name), ["Pessoal"])
        XCTAssertEqual(registry.directory(of: registry.all[0]), folder, "the default profile keeps the old folder")

        let work = try registry.create(name: "  Trabalho  à distância ", emoji: "💼")
        XCTAssertTrue(work.id.hasPrefix("trabalho-a-distancia-"), work.id)
        XCTAssertEqual(work.displayName, "💼 Trabalho à distância")
        XCTAssertNotNil(work.webData)
        XCTAssertEqual(ProfileRegistry(root: folder).all.map(\.id), ["Default", work.id])
        XCTAssertEqual(registry.find("trabalho a distancia"), work)

        let renamed = try registry.rename(work.id, name: "Cliente")
        XCTAssertEqual(renamed.webData, work.webData, "the sign-ins stay")
        XCTAssertNil(renamed.emoji)

        let dir = registry.directory(of: renamed)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        try registry.delete(renamed)
        XCTAssertFalse(FileManager.default.fileExists(atPath: dir.path))
        XCTAssertEqual(registry.all.count, 1)
        XCTAssertThrowsError(try registry.delete(registry.all[0]))
    }

    func testDangerousOrBrokenListsAreIgnored() throws {
        let file = folder.appendingPathComponent("profiles.json")
        try Data(#"[{"id":"..","name":"x"},{"id":"a/b","name":"y"},{"id":"ok-1","name":"Bom"},{"id":"ok-1","name":"Repetido"}]"#.utf8).write(to: file)
        XCTAssertEqual(ProfileRegistry(root: folder).all.map(\.name), ["Pessoal", "Bom"])
        try Data("não é json".utf8).write(to: file)
        XCTAssertEqual(ProfileRegistry(root: folder).all.map(\.name), ["Pessoal"])
    }

    func testSyncFolderIsTheOneTheOtherSystemsUse() {
        let drive = URL(fileURLWithPath: "/drive/DogBrowser")
        var work = Profile(id: "t-1", name: "Trabalho: A/B.", webData: UUID())
        XCTAssertEqual(work.syncFolder(chosen: drive).path, "/drive/DogBrowser/Perfis/Trabalho_ A_B")
        XCTAssertEqual(work.syncFolder(chosen: work.syncFolder(chosen: drive)), work.syncFolder(chosen: drive), "choosing it again changes nothing")
        work.name = "Outro"
        XCTAssertEqual(work.syncFolder(chosen: URL(fileURLWithPath: "/drive")).path, "/drive/DogBrowser/Perfis/Outro")
        XCTAssertEqual(Profile(id: Profile.defaultId, name: "Pessoal").syncFolder(chosen: drive), drive)
    }

    func testOnlyOneOwnerPerLock() {
        let file = folder.appendingPathComponent("lock")
        var first: FileLock? = FileLock(file)
        XCTAssertTrue(first!.tryLock())
        let second = FileLock(file)
        XCTAssertFalse(second.tryLock())
        XCTAssertEqual(second.owner, getpid())
        first = nil
        XCTAssertTrue(second.tryLock())
    }

    // MARK: linked .conf

    private func touch(_ file: URL, _ text: String, secondsAhead: Double) throws {
        try Data(text.utf8).write(to: file)
        try FileManager.default.setAttributes([.modificationDate: Date().addingTimeInterval(secondsAhead)], ofItemAtPath: file.path)
    }

    func testLinkedFileFollowsTheProfileAndBack() throws {
        let db = SqliteStore.inMemory()
        let sites = SiteRuleSet()
        let link = ConfLink(db: db, sites: sites)
        let file = folder.appendingPathComponent("dog.conf")
        db.setSetting("appearance.theme", "dark")

        XCTAssertEqual(try link.link(file, profileName: "Mac"), [])
        XCTAssertTrue(try String(contentsOf: file, encoding: .utf8).contains("tema = escuro"), "a new file starts from the profile")
        XCTAssertNil(try link.loadIfChanged(), "its own writing is not a change")

        try touch(file, "[aparencia]\ntema = claro\n[sites]\na.com = links_no_lugar\nb.com = voar\n", secondsAhead: 5)
        XCTAssertEqual(try link.loadIfChanged()?.count, 1)
        XCTAssertEqual(db.getSetting("appearance.theme"), "light")
        XCTAssertTrue(sites.rule(for: "a.com").linksInPlace)
        XCTAssertNil(try link.loadIfChanged())

        db.setSetting("appearance.accent", "cereja")
        try link.write(profileName: "Mac")
        XCTAssertTrue(try String(contentsOf: file, encoding: .utf8).contains("destaque = cereja"))
        XCTAssertNil(try link.loadIfChanged())

        link.unlink()
        try touch(file, "[aparencia]\ntema = escuro\n", secondsAhead: 9)
        XCTAssertNil(try link.loadIfChanged())
        XCTAssertEqual(db.getSetting("appearance.theme"), "light")
    }

    func testAnExistingFileWinsAndSymbolicLinksStay() throws {
        let db = SqliteStore.inMemory()
        let link = ConfLink(db: db, sites: SiteRuleSet())
        let real = folder.appendingPathComponent("real.conf"), alias = folder.appendingPathComponent("dog.conf")
        try touch(real, "[aparencia]\ndestaque = oceano\n", secondsAhead: 0)
        try FileManager.default.createSymbolicLink(at: alias, withDestinationURL: real)
        _ = try link.link(alias, profileName: "Mac")
        XCTAssertEqual(db.getSetting("appearance.accent"), "oceano")
        db.setSetting("appearance.accent", "lavanda")
        try link.write(profileName: "Mac")
        XCTAssertTrue(try String(contentsOf: real, encoding: .utf8).contains("lavanda"))
        XCTAssertEqual(try FileManager.default.destinationOfSymbolicLink(atPath: alias.path), real.path)
        XCTAssertThrowsError(try link.link(folder.appendingPathComponent("não/existe/dog.conf"), profileName: "Mac"))
        XCTAssertEqual(link.file?.lastPathComponent, "dog.conf", "a link that failed leaves the old one")
    }
}
