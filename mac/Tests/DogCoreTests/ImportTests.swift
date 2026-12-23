import XCTest
@testable import DogCore

final class ImportTests: XCTestCase {
    let store = TrailStore(repo: InMemoryTrailRepository())

    static let chromeJson = """
    {"checksum":"x","roots":{
      "bookmark_bar":{"name":"Bookmarks bar","type":"folder","children":[
        {"name":"Gmail","type":"url","url":"https://mail.google.com/"},
        {"name":"Trabalho","type":"folder","children":[
          {"name":"Claude","type":"url","url":"https://claude.ai/"},
          {"name":"Config","type":"url","url":"chrome://settings/"}]},
        {"name":"Vazia","type":"folder","children":[]}]},
      "other":{"name":"Other bookmarks","type":"folder","children":[{"name":"YouTube","type":"url","url":"https://www.youtube.com/"}]},
      "synced":{"name":"Mobile bookmarks","type":"folder","children":[]}},"version":1}
    """

    // MARK: bookmarks

    func testChromiumFileBecomesAFarejada() throws {
        let bookmarks = try BookmarkImport.parse(Data(Self.chromeJson.utf8))
        XCTAssertEqual(bookmarks.map(\.title), ["Barra de favoritos", "Outros favoritos"])
        XCTAssertEqual(bookmarks[0].children.map(\.title), ["Gmail", "Trabalho"])
        XCTAssertEqual(bookmarks.map(\.linkCount), [2, 1], "internal addresses and empty folders are left out")

        let head = try XCTUnwrap(BookmarkImport.importInto(store, bookmarks, title: "Favoritos do Chrome"))
        XCTAssertEqual(head.kind, .trailhead)
        let bar = store.children(of: head.id)[0]
        XCTAssertEqual(bar.kind, .folder)
        XCTAssertEqual(store.children(of: bar.id)[0].url, "https://mail.google.com/")
        XCTAssertEqual(store.children(of: store.children(of: bar.id)[1].id).map(\.title), ["Claude"])
    }

    func testExportedHtmlKeepsNestingAndEntities() throws {
        let html = """
        <!DOCTYPE NETSCAPE-Bookmark-file-1>
        <TITLE>Bookmarks</TITLE>
        <H1>Bookmarks</H1>
        <DL><p>
            <DT><H3 ADD_DATE="1" PERSONAL_TOOLBAR_FOLDER="true">Barra de favoritos</H3>
            <DL><p>
                <DT><A HREF="https://fastmail.com/" ADD_DATE="1" ICON="data:image/png;base64,AAA">Fastmail &amp; cia &#39;s &#x2764;</A>
                <DT><H3>Notícias</H3>
                <DL><p>
                    <DT><A HREF="https://example.com/?a=1&amp;b=2">Exemplo</A>
                    <DT><A HREF="javascript:alert(1)">Bookmarklet</A>
                </DL><p>
            </DL><p>
            <DT><A HREF="https://www.youtube.com/">YouTube</A>
        </DL><p>
        """
        let items = try BookmarkImport.parse(Data(html.utf8))
        XCTAssertEqual(items.map(\.title), ["Barra de favoritos", "YouTube"])
        XCTAssertEqual(items[0].children[0].title, "Fastmail & cia 's ❤")
        XCTAssertEqual(items[0].children[1], Bookmark(title: "Notícias", url: nil, children: [Bookmark(title: "Exemplo", url: "https://example.com/?a=1&b=2")]))
        XCTAssertEqual(BookmarkImport.decodeEntities("&amp;lt; &#0; &bogus;"), "&lt; \u{0} &bogus;")
    }

    func testNothingToImport() throws {
        XCTAssertNil(BookmarkImport.importInto(store, try BookmarkImport.parse(Data("<p>oi</p>".utf8)), title: "X"))
        XCTAssertEqual(store.count, 0)
        XCTAssertThrowsError(try BookmarkImport.parse(Data("{}".utf8)))
    }

    func testFindsBrowserProfilesWithTheirNames() throws {
        let support = FileManager.default.temporaryDirectory.appendingPathComponent("dog-bm-" + UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: support) }
        let chrome = support.appendingPathComponent("Google/Chrome")
        for profile in ["Profile 2", "Default", "System Profile"] {
            let dir = chrome.appendingPathComponent(profile)
            try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            try Data(Self.chromeJson.utf8).write(to: dir.appendingPathComponent("Bookmarks"))
        }
        try Data(#"{"profile":{"info_cache":{"Default":{"name":"Pessoal"},"Profile 2":{"name":"Trabalho"}}}}"#.utf8)
            .write(to: chrome.appendingPathComponent("Local State"))
        // No Bookmarks file: not listed.
        try FileManager.default.createDirectory(at: support.appendingPathComponent("Microsoft Edge/Default"), withIntermediateDirectories: true)
        XCTAssertEqual(BookmarkImport.findSources(in: support).map(\.displayName), ["Google Chrome (Pessoal)", "Google Chrome (Trabalho)"])
    }

    // MARK: Markdown

    func testMarkdownRoundTrips() {
        let head = store.createTrailhead(title: "Pesquisa")
        let a = store.addChildPage(parentId: head.id, url: "https://a.com", title: "Página [A]")
        store.addChildPage(parentId: a.id, url: "https://a.com/1", title: "A1")
        store.addChildPage(parentId: head.id, url: "https://b.com/x (y)", title: "B")
        let markdown = MarkdownTrails.export(store, head.id)
        XCTAssertEqual(markdown, """
        - Pesquisa
          - [Página \\[A\\]](https://a.com)
            - [A1](https://a.com/1)
          - [B](https://b.com/x%20(y%29)

        """)

        let target = store.createTrailhead(title: "Importada")
        let top = MarkdownTrails.importList(store, into: target.id, markdown)
        XCTAssertEqual(top.map(\.kind), [.folder])
        let pages = store.children(of: top[0].id)
        XCTAssertEqual(pages.map(\.title), ["Página [A]", "B"])
        XCTAssertEqual(store.children(of: pages[0].id).first?.url, "https://a.com/1")
    }

    func testMarkdownFromOtherApps() {
        let head = store.createTrailhead(title: "X")
        let top = MarkdownTrails.importList(store, into: head.id, """
        # Links

        * [ ] [Tarefa](https://todo.com)
        \t* https://bare.com
        1. Pasta
           - [Dentro](https://in.com)
           - [Local](file:///etc/passwd)
        """)
        XCTAssertEqual(top.map(\.title), ["Tarefa", "Pasta"])
        XCTAssertEqual(store.children(of: top[0].id).first?.url, "https://bare.com")
        let inside = store.children(of: top[1].id)
        XCTAssertEqual(inside.map(\.title), ["Dentro", "Local"])
        XCTAssertNil(inside[1].url)
        XCTAssertTrue(MarkdownTrails.importList(store, into: head.id, "só um texto").isEmpty)
    }
}
