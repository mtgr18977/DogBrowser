import XCTest
@testable import DogCore

final class DownloadsAndUpdatesTests: XCTestCase {
    func testDownloadsList() {
        let db = SqliteStore.inMemory()
        var a = db.addDownload(url: "https://a.com/f.zip", path: "/tmp/f.zip", totalBytes: 100)
        let b = db.addDownload(url: "https://b.com/g.pdf", path: "/tmp/g.pdf", totalBytes: 0)
        a.receivedBytes = 100
        a.state = .completed
        db.updateDownload(a)
        XCTAssertEqual(db.loadDownloads(), [b, a], "newest first")
        XCTAssertEqual(a.fraction, 1)
        XCTAssertNil(b.fraction)
        XCTAssertEqual(b.fileName, "g.pdf")

        db.clearFinishedDownloads()
        XCTAssertEqual(db.loadDownloads().map(\.id), [b.id])
        db.interruptUnfinishedDownloads()
        XCTAssertEqual(db.loadDownloads().first?.state, .interrupted)
        XCTAssertNotNil(db.loadDownloads().first?.error)
        db.deleteDownload(b.id)
        XCTAssertTrue(db.loadDownloads().isEmpty)
    }

    static let releaseJson = """
    {"tag_name":"v0.1.80","html_url":"https://github.com/mtgr18977/DogBrowser/releases/tag/v0.1.80","draft":false,"prerelease":false,"assets":[
      {"name":"DogBrowser-Setup-0.1.80-x64.exe","size":9,"browser_download_url":"https://github.com/mtgr18977/DogBrowser/releases/download/v0.1.80/DogBrowser-Setup-0.1.80-x64.exe"},
      {"name":"DogBrowser-0.1.80-macOS.dmg","size":100,"digest":"sha256:CD00e292c5970d3c5e2f0ffa5171e555bc46bfc4faddfb4a418b6840b86e79a3",
       "browser_download_url":"https://github.com/mtgr18977/DogBrowser/releases/download/v0.1.80/DogBrowser-0.1.80-macOS.dmg"}]}
    """

    private func parse(_ json: String, current: String = "0.1.79") -> UpdateInfo? {
        UpdateInfo.parse(Data(json.utf8), current: AppVersion(current)!)
    }

    func testFindsANewerDmg() throws {
        let update = try XCTUnwrap(parse(Self.releaseJson))
        XCTAssertEqual(update.version.description, "0.1.80")
        XCTAssertEqual(update.dmgUrl.lastPathComponent, "DogBrowser-0.1.80-macOS.dmg")
        XCTAssertEqual(update.sha256, "cd00e292c5970d3c5e2f0ffa5171e555bc46bfc4faddfb4a418b6840b86e79a3")
        XCTAssertNotNil(parse(Self.releaseJson, current: "0.1.9"), "versions compare as numbers")
    }

    func testWhatIsNotAnUpdate() {
        XCTAssertNil(parse(Self.releaseJson, current: "0.1.80"))
        XCTAssertNil(parse(Self.releaseJson, current: "0.2"))
        XCTAssertNil(parse(Self.releaseJson.replacingOccurrences(of: "\"prerelease\":false", with: "\"prerelease\":true")))
        XCTAssertNil(parse(Self.releaseJson.replacingOccurrences(of: "https://github.com/mtgr18977/DogBrowser/releases/download", with: "https://evil.example")))
        XCTAssertNil(parse("{\"message\":\"rate limit\"}"))
        XCTAssertNil(parse(Self.releaseJson.replacingOccurrences(of: "sha256:", with: "md5:"))?.sha256)
        XCTAssertNil(AppVersion("v1.2.3-beta"))
        XCTAssertNil(AppVersion("build-12"))
    }

    func testChecksOnceADay() {
        let now = Stamp.now()
        XCTAssertTrue(UpdateInfo.isDue(lastCheck: nil, now: now))
        XCTAssertFalse(UpdateInfo.isDue(lastCheck: now.adding(seconds: -3 * 3600).iso, now: now))
        XCTAssertTrue(UpdateInfo.isDue(lastCheck: now.adding(seconds: -2 * 86_400).iso, now: now))
    }
}
