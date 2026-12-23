import XCTest
@testable import DogCore

/// DOG_BLOCK_LIB is native/dogblock's library; DOG_SCRIPTLETS is scriptlets.json, for the real lists in DOG_LISTS_DIR.
final class YouTubeAdsTests: XCTestCase {
    private let environment = ProcessInfo.processInfo.environment

    private func library() throws -> URL {
        guard let path = environment["DOG_BLOCK_LIB"] else { throw XCTSkip("DOG_BLOCK_LIB not set") }
        return URL(fileURLWithPath: path)
    }

    func testPicksTheScriptletsOfEachHost() throws {
        let body = Data("function dogTest(what) { window.dog = what; }".utf8).base64EncodedString()
        let scriptlets = #"[{"name":"dog-test.js","aliases":[],"kind":{"mime":"application/javascript"},"content":"\#(body)","permission":1}]"#
        let lists = ["www.youtube.com##+js(dog-test, principal)", "music.youtube.com##+js(dog-test, musica)\nexample.com##+js(dog-test, outro)"]
        let script = try XCTUnwrap(YouTubeAds.script(library: try library(), scriptlets: scriptlets, lists: lists))
        XCTAssertTrue(script.contains("case 'www.youtube.com'") && script.contains("principal"), script)
        XCTAssertTrue(script.contains("case 'music.youtube.com'") && script.contains("musica"))
        XCTAssertFalse(script.contains("case 'tv.youtube.com'") || script.contains("outro"))
        XCTAssertNil(try YouTubeAds.script(library: try library(), scriptlets: scriptlets, lists: ["||ads.example^"]))
        XCTAssertThrowsError(try YouTubeAds.script(library: try library(), scriptlets: "{", lists: lists))
    }

    func testAMissingLibraryIsAnError() {
        XCTAssertThrowsError(try YouTubeAds.script(library: URL(fileURLWithPath: "/nada/libdogblock.dylib"), scriptlets: "[]", lists: []))
    }

    func testRealLists() throws {
        guard let file = environment["DOG_SCRIPTLETS"], let folder = environment["DOG_LISTS_DIR"] else { throw XCTSkip("no real lists") }
        let lists = try ["filters.txt", "quick-fixes.txt"].map { try String(contentsOfFile: folder + "/" + $0, encoding: .utf8) }
        let script = try XCTUnwrap(YouTubeAds.script(library: try library(), scriptlets: String(contentsOfFile: file, encoding: .utf8), lists: lists))
        XCTAssertTrue(script.contains("case 'www.youtube.com'") && script.contains("adPlacements"))
        XCTAssertTrue(script.contains("case 'www.youtube-nocookie.com'"))
    }
}
