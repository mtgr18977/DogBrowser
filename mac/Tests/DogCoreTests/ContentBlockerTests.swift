import XCTest
@testable import DogCore
#if canImport(WebKit)
import WebKit
#endif

final class ContentBlockerTests: XCTestCase {
    func rules(_ list: String) -> [[String: Any]] {
        let r = ContentBlockerConverter.convert(lists: [list])
        return try! JSONSerialization.jsonObject(with: Data(r.json.utf8)) as! [[String: Any]]
    }

    func trigger(_ r: [String: Any]) -> [String: Any] { r["trigger"] as! [String: Any] }
    func action(_ r: [String: Any]) -> [String: Any] { r["action"] as! [String: Any] }

    func testDomainAnchorAndOptions() {
        let r = rules("||ads.example.com^$third-party,script,domain=a.com|b.com")
        XCTAssertEqual(r.count, 1)
        let t = trigger(r[0])
        XCTAssertEqual(t["url-filter"] as? String, #"^[^:]+://+([^:/]+\.)?ads\.example\.com[^a-zA-Z0-9_.%-]"#)
        XCTAssertEqual(t["load-type"] as? [String], ["third-party"])
        XCTAssertEqual(t["resource-type"] as? [String], ["script"])
        XCTAssertEqual(t["if-domain"] as? [String], ["*a.com", "*b.com"])
        XCTAssertEqual(action(r[0])["type"] as? String, "block")
    }

    func testFilterMatchesLikeABlocker() throws {
        let filter = trigger(rules("||ads.example.com^")[0])["url-filter"] as! String
        let re = try NSRegularExpression(pattern: filter, options: [.caseInsensitive])
        func matches(_ s: String) -> Bool { re.firstMatch(in: s, range: NSRange(s.startIndex..., in: s)) != nil }
        XCTAssertTrue(matches("https://ads.example.com/banner.js"))
        XCTAssertTrue(matches("https://cdn.ads.example.com/x"))
        XCTAssertFalse(matches("https://ads.example.company.com/"))
        XCTAssertFalse(matches("https://example.com/?u=ads.example.com.br"))
    }

    func testExceptionsComeLastAndDocumentExceptionsCoverThePage() {
        let r = rules("""
        @@||good.example^$document
        ||tracker.example^
        @@||tracker.example/ok.js
        example.com##.banner
        """)
        XCTAssertEqual(r.map { action($0)["type"] as! String }, ["block", "css-display-none", "ignore-previous-rules", "ignore-previous-rules"])
        XCTAssertEqual(trigger(r[3])["if-domain"] as? [String], ["*good.example"])
    }

    func testElementHiding() {
        let r = rules("""
        ##.ad-box
        ###sidebar-ad
        example.com,~sub.example.com##.promo
        ~news.example##.sponsor
        example.com#@#.ad-box
        """)
        let hides = r.filter { action($0)["type"] as? String == "css-display-none" }
        XCTAssertEqual(hides.count, 4)
        let generic = hides.first { (action($0)["selector"] as! String).contains("#sidebar-ad") }!
        XCTAssertNil(trigger(generic)["unless-domain"])
        let adBox = hides.first { action($0)["selector"] as? String == ".ad-box" }!
        XCTAssertEqual(trigger(adBox)["unless-domain"] as? [String], ["*example.com"])
        let promo = hides.first { action($0)["selector"] as? String == ".promo" }!
        XCTAssertEqual(trigger(promo)["if-domain"] as? [String], ["*example.com"])
        XCTAssertNil(trigger(promo)["unless-domain"])
        let sponsor = hides.first { action($0)["selector"] as? String == ".sponsor" }!
        XCTAssertEqual(trigger(sponsor)["unless-domain"] as? [String], ["*news.example"])
    }

    func testSkipsWhatWebKitCannotDo() {
        let list = """
        ! comment
        [Adblock Plus 2.0]
        /banner[0-9]+\\.js/
        ||example.com^$redirect=noopjs
        ||example.com^$csp=script-src 'none'
        youtube.com##+js(json-prune, playerResponse.adPlacements)
        example.com##div:has-text(Patrocinado)
        example.com#?#.x:-abp-has(.y)
        ||ünïcode.example^
        *
        """
        let r = ContentBlockerConverter.convert(lists: [list])
        XCTAssertEqual(r.ruleCount, 0)
        XCTAssertEqual(r.skipped, 8)
    }

    func testNegatedTypesBecomeTheRest() {
        let t = trigger(rules("||cdn.example^$~image,~script")[0])
        let types = t["resource-type"] as! [String]
        XCTAssertFalse(types.contains("image"))
        XCTAssertFalse(types.contains("script"))
        XCTAssertTrue(types.contains("raw"))
    }

    #if canImport(WebKit)
    /// Converts the real lists (downloaded by CI into DOG_LISTS_DIR) and has WebKit compile them:
    /// one rule WebKit rejects would make the whole list fail, so this is the test that matters.
    @MainActor
    func testRealListsCompileInWebKit() async throws {
        guard let dir = ProcessInfo.processInfo.environment["DOG_LISTS_DIR"] else {
            throw XCTSkip("DOG_LISTS_DIR not set")
        }
        let lists = try ["easylist.txt", "easyprivacy.txt"].map { try String(contentsOfFile: dir + "/" + $0, encoding: .utf8) }
        let started = Date()
        let r = ContentBlockerConverter.convert(lists: lists)
        let converted = Date().timeIntervalSince(started)
        XCTAssertGreaterThan(r.ruleCount, 20_000)
        let store = try XCTUnwrap(WKContentRuleListStore(url: FileManager.default.temporaryDirectory.appendingPathComponent("dog-rules-" + UUID().uuidString)))
        let compileStart = Date()
        let list: WKContentRuleList? = try await withCheckedThrowingContinuation { cont in
            store.compileContentRuleList(forIdentifier: "test", encodedContentRuleList: r.json) { list, error in
                if let error { cont.resume(throwing: error) } else { cont.resume(returning: list) }
            }
        }
        XCTAssertNotNil(list)
        let summary = String(format: "rules=%d network=%d cosmetic=%d exceptions=%d skipped=%d convert=%.1fs compile=%.1fs",
                             r.ruleCount, r.networkRules, r.cosmeticRules, r.exceptionRules, r.skipped, converted, Date().timeIntervalSince(compileStart))
        print("CONTENT-BLOCKER " + summary)
        if let out = ProcessInfo.processInfo.environment["DOG_BENCH_OUT"] {
            try? summary.write(toFile: out, atomically: true, encoding: .utf8)
        }
    }
    #endif
}
