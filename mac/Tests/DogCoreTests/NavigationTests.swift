import XCTest
@testable import DogCore

final class NavigationTests: XCTestCase {
    func testNormalizerMatchesWindows() {
        XCTAssertEqual(UrlNormalizer.normalize("https://www.Example.com/a/?utm_source=x&id=2#top"), "example.com/a?id=2")
        XCTAssertEqual(UrlNormalizer.normalize("http://example.com:8080/"), "example.com:8080/")
        XCTAssertTrue(UrlNormalizer.areSamePage("http://example.com", "https://www.example.com/"))
        XCTAssertNil(UrlNormalizer.normalize("about:blank"))
        XCTAssertEqual(UrlNormalizer.hostOf("https://www.mail.google.com/x"), "mail.google.com")
    }

    func testCommandParser() {
        XCTAssertEqual(CommandParser.toUrl("example.com"), "https://example.com")
        XCTAssertEqual(CommandParser.toUrl("https://a.com/x?y=1"), "https://a.com/x?y=1")
        XCTAssertEqual(CommandParser.toUrl("localhost:3000"), "http://localhost:3000")
        XCTAssertEqual(CommandParser.toUrl("192.168.0.1:8080"), "https://192.168.0.1:8080")
        XCTAssertEqual(CommandParser.toUrl("cachorro caramelo"), "https://duckduckgo.com/?q=cachorro%20caramelo")
        XCTAssertEqual(CommandParser.toUrl("são paulo", searchTemplate: "https://www.google.com/search?q={0}"),
                       "https://www.google.com/search?q=s%C3%A3o%20paulo")
    }

    func testRouter() {
        let store = TrailStore(repo: InMemoryTrailRepository())
        let rules = SiteRuleSet()
        let router = NavigationRouter(store: store, rules: rules)
        let typed = router.route(NavigationRequest(targetUrl: "https://a.com", sourceNodeId: nil, origin: .typed))!
        XCTAssertEqual(store.get(typed.parentId!)?.kind, .trailhead)

        let child = router.route(NavigationRequest(targetUrl: "https://b.com", sourceNodeId: typed.id, origin: .linkClick))!
        XCTAssertEqual(child.parentId, typed.id)

        let sibling = router.route(NavigationRequest(targetUrl: "https://c.com", sourceNodeId: child.id, origin: .linkClick, modifiers: .shift))!
        XCTAssertEqual(sibling.parentId, typed.id)

        let again = router.decide(NavigationRequest(targetUrl: "https://www.b.com/", sourceNodeId: typed.id, origin: .linkClick))
        XCTAssertEqual(again.action, .focusExisting)
        XCTAssertEqual(again.nodeId, child.id)

        let dup = router.decide(NavigationRequest(targetUrl: "https://b.com", sourceNodeId: typed.id, origin: .linkClick, modifiers: .option))
        XCTAssertEqual(dup.action, .createChild)

        let popup = router.decide(NavigationRequest(targetUrl: "https://login.example", sourceNodeId: typed.id, origin: .newWindow, hasWindowFeatures: true))
        XCTAssertEqual(popup.action, .openPopup)

        XCTAssertEqual(router.decide(NavigationRequest(targetUrl: "https://a.com/#x", sourceNodeId: typed.id, origin: .linkClick)).action, .stayInPage)
    }

    func testSiteRulesPickTheMostSpecific() {
        let rules = SiteRuleSet(userRules: [SiteRule(domain: "google.com", adblockPaused: true, updatedAt: .now())])
        XCTAssertTrue(rules.rule(for: "https://mail.google.com/mail/u/0").linksInPlace)
        XCTAssertTrue(rules.rule(for: "https://www.google.com/search").adblockPaused)
        XCTAssertFalse(rules.rule(for: "https://example.com").linksInPlace)
        XCTAssertEqual(rules.userRules.count, 1)
    }
}
