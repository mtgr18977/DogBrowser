import XCTest
@testable import DogCore

final class UrlSafetyTests: XCTestCase {
    func testOnlyWebAddressesCountAsWeb() {
        XCTAssertTrue(UrlSafety.isWeb("https://example.com"))
        XCTAssertTrue(UrlSafety.isWeb("http://example.com/a?b=1"))
        XCTAssertFalse(UrlSafety.isWeb("file:///Users/x/secret.txt"))
        XCTAssertFalse(UrlSafety.isWeb("javascript:alert(1)"))
        XCTAssertFalse(UrlSafety.isWeb("data:text/html,x"))
        XCTAssertFalse(UrlSafety.isWeb("about:blank"))
        XCTAssertFalse(UrlSafety.isWeb(nil))
    }

    func testExternalApps() {
        XCTAssertTrue(UrlSafety.isExternalApp("mailto:a@b.com"))
        XCTAssertTrue(UrlSafety.isExternalApp("zoommtg://zoom.us/join?confno=1"))
        XCTAssertFalse(UrlSafety.isExternalApp("https://example.com"))
        XCTAssertFalse(UrlSafety.isExternalApp("file:///x"))
        XCTAssertFalse(UrlSafety.isExternalApp("javascript:alert(1)"))
    }

    func testBadSearchTemplateFallsBackToDefault() {
        XCTAssertEqual(CommandParser.toUrl("dog browser", searchTemplate: "javascript:alert('{0}')"),
                       "https://duckduckgo.com/?q=dog%20browser")
        XCTAssertEqual(CommandParser.toUrl("dog browser", searchTemplate: "https://example.com/"),
                       "https://duckduckgo.com/?q=dog%20browser")
    }

    func testSyncFileCannotPlantLocalOrScriptAddresses() {
        let store = TrailStore(repo: InMemoryTrailRepository())
        let now = Stamp.now()
        func page(_ uid: String, _ url: String) -> RemoteNode {
            RemoteNode(uid: uid, parentUid: nil, sortKey: 1, kind: .page, title: uid, url: url,
                       emoji: nil, note: nil, faviconUrl: nil, createdAt: now, closedAt: nil, updatedAt: now)
        }
        _ = store.applyRemote([page("a", "https://example.com"), page("b", "file:///etc/passwd"), page("c", "javascript:alert(1)")],
                              tombstones: [])
        let byTitle = Dictionary(uniqueKeysWithValues: store.children(of: nil).map { ($0.title, $0) })
        XCTAssertEqual(byTitle["a"]?.url, "https://example.com")
        XCTAssertNil(byTitle["b"]?.url)
        XCTAssertNil(byTitle["c"]?.url)
    }
}
