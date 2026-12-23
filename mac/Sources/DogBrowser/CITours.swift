import AppKit
import DogCore
import WebKit

/// `--smoke-test <file>`: proves the real app works end to end on a CI Mac. It types an address,
/// waits for the page, clicks a link through the injected page script and checks that the link
/// became a child page in the Farejadas tree, then writes "ok ..." or "fail ..." and quits.
@MainActor
struct SmokeTest {
    /// The last private window opened.
    static weak var privateModel: BrowserModel?

    let model: BrowserModel
    let output: String

    func run() {
        Task { @MainActor in
            var log: [String] = []
            func finish(_ ok: Bool, _ detail: String) -> Never {
                let text = (ok ? "ok " : "fail ") + detail + "\n" + log.joined(separator: "\n") + "\n"
                try? text.write(toFile: output, atomically: true, encoding: .utf8)
                exit(ok ? 0 : 1)
            }
            do {
                model.navigate(typed: "example.com")
                guard let first = model.currentNode, first.kind == .page else { finish(false, "typing did not create a page") }
                log.append("page \(first.id) created under farejada \(model.currentTrailheadId ?? -1)")
                try await waitFor(seconds: 45, "example.com to load") {
                    model.pages.liveViews[first.id]?.isLoading == false && (model.trails.get(first.id)?.title.contains("Example") ?? false)
                }
                log.append("title: \(model.trails.get(first.id)?.title ?? "")")
                // Click the page's only link, as a user would: the page script must turn it into a child page.
                let wv = model.pages.liveViews[first.id]!
                _ = try? await wv.evaluateJavaScript("document.querySelector('a').click(); true")
                try await waitFor(seconds: 20, "the link to become a child page") {
                    !model.trails.children(of: first.id).isEmpty
                }
                let child = model.trails.children(of: first.id)[0]
                log.append("child page: \(child.url ?? "")")
                try await waitFor(seconds: 45, "the child page to load") {
                    model.pages.liveViews[child.id]?.isLoading == false && !(model.trails.get(child.id)?.title.isEmpty ?? true)
                }
                log.append("child title: \(model.trails.get(child.id)?.title ?? "")")
                guard model.currentId == child.id else { finish(false, "the child page was not selected") }
                // Close and reopen, like ⌘W and ⇧⌘T.
                model.close(child.id)
                guard model.currentId == first.id else { finish(false, "closing did not go back to the parent") }
                model.reopenLastClosed()
                guard model.currentId == child.id else { finish(false, "reopening failed") }
                try await checkPageTools(log: &log)
                // The rows the sidebar shows.
                log.append("sidebar: " + model.rows.map { String(repeating: "  ", count: $0.depth) + $0.title }.joined(separator: " | "))
                log.append(try await checkPrivateWindow(normalPage: first.id))
                finish(true, "farejada with \(model.trails.count) nodes")
            } catch {
                finish(false, "\(error)")
            }
        }
    }
}

extension SmokeTest {
    /// Find in page, the reading mode, the tree's drag and drop and Markdown, on the page now shown.
    private func checkPageTools(log: inout [String]) async throws {
        guard let id = model.currentId, let wv = model.pages.liveViews[id] else { throw Failed(what: "no page is shown") }
        try await waitFor(seconds: 45, "the reopened page to load") { !wv.isLoading && wv.url?.host != nil }
        let article = """
            document.body.replaceChildren(...Array.from({ length: 12 }, (_, i) => {
                const p = document.createElement('p');
                p.textContent = `Parágrafo ${i}: o cachorro caramelo fareja a rua inteira, volta para casa e dorme na varanda, `.repeat(4);
                return p;
            })); true
            """
        _ = try await wv.evaluateJavaScript(article)

        model.openFind()
        model.findText = "varanda"
        model.findTyped()
        try await Task.sleep(nanoseconds: 1_000_000_000)
        let selected = try await wv.evaluateJavaScript("getSelection().toString()") as? String
        guard selected == "varanda" else { throw Failed(what: "find selected '\(selected ?? "nothing")'") }
        model.findText = "gato siamês"
        model.findNext()
        try await waitFor(seconds: 5, "the search without a match") { model.findFailed }
        model.closeFind()
        log.append("find in page: ok")

        model.toggleReader()
        try await waitFor(seconds: 10, "the reading mode to open") { model.readerOpen }
        let text = try await wv.evaluateJavaScript("document.querySelector('dog-reader').shadowRoot.querySelector('.content').textContent.length") as? Int ?? 0
        guard text > 1000 else { throw Failed(what: "the reading view has \(text) characters") }
        // A choice made in the Aa panel is saved, and the × button tells the app.
        _ = try await wv.evaluateJavaScript("document.querySelector('dog-reader').shadowRoot.querySelector('[data-theme=sepia]').click()")
        try await waitFor(seconds: 5, "the reading theme to be saved") { model.db.getSetting("reader.theme") == "sepia" }
        _ = try await wv.evaluateJavaScript("document.querySelector('dog-reader').shadowRoot.querySelector('.end button').click()")
        try await waitFor(seconds: 5, "the reading mode to close") { !model.readerOpen }
        log.append("reading mode: ok, \(text) characters")

        let before = model.trails.get(id)?.parentId
        let folder = model.trails.createFolder(title: "Pasta")
        model.drop(id, on: folder.id, .into)
        guard model.trails.get(id)?.parentId == folder.id, model.rows.contains(where: { $0.id == id }) else { throw Failed(what: "the drop did not move the page") }
        model.setEmoji(folder.id, "🐕")
        model.copyMarkdown(folder.id)
        let markdown = NSPasteboard.general.string(forType: .string) ?? ""
        guard markdown.hasPrefix("- 🐕 Pasta\n  - [") else { throw Failed(what: "Markdown: \(markdown)") }
        model.importMarkdown()
        guard model.currentNode?.title == "Importada", !model.trails.children(of: model.currentId).isEmpty else { throw Failed(what: "the Markdown was not imported") }
        model.close(model.currentId!)
        if let before { model.drop(id, on: before, .into) }
        model.close(folder.id)
        model.select(id)
        log.append("drag, emoji and Markdown: ok")
    }
}

struct Failed: Error, CustomStringConvertible {
    let what: String
    var description: String { what }
}

extension SmokeTest {
    private static let secret = "segredo-anonimo"

    /// Opens a private window from the menu, gives it something to remember, closes it and looks for traces.
    private func checkPrivateWindow(normalPage: Int64) async throws -> String {
        try chooseMenuItem("Nova janela anônima")
        try await waitFor(seconds: 20, "the private window") { Self.privateModel != nil }
        guard let hidden = Self.privateModel else { throw Timeout(what: "the private window") }
        try await waitFor(seconds: 10, "the private window to come to the front") { NSApp.keyWindow?.title == "Janela anônima" }
        try expect(hidden.isPrivate && !hidden.websiteData.isPersistent && hidden.trails.openPagesInTreeOrder().isEmpty, "a clean private window")

        // The menus act on the window in front.
        let before = (model.trails.count, hidden.trails.count)
        try chooseMenuItem("Nova farejada")
        try await waitFor(seconds: 5, "the menu to act on the private window") { hidden.trails.count == before.1 + 1 }
        try expect(model.trails.count == before.0, "the normal window to stay as it was")

        hidden.navigate(typed: "https://example.com/?\(Self.secret)")
        guard let page = hidden.currentNode, page.kind == .page else { throw Timeout(what: "the private page") }
        try await waitFor(seconds: 45, "the private page to load") {
            hidden.pages.liveViews[page.id]?.isLoading == false && (hidden.trails.get(page.id)?.title.contains("Example") ?? false)
        }
        let read = "document.cookie + ' ' + localStorage.getItem('nota')"
        let write = "document.cookie = 'nota=\(Self.secret);max-age=9999'; localStorage.setItem('nota', '\(Self.secret)'); "
        let inside = try await hidden.pages.liveViews[page.id]!.evaluateJavaScript(write + read) as? String
        try expect(inside == "nota=\(Self.secret) \(Self.secret)", "the private page to store data, got \(inside ?? "nothing")")
        model.select(normalPage)
        let outside = try await model.pages.liveViews[normalPage]!.evaluateJavaScript(read) as? String
        try expect(outside?.contains(Self.secret) == false, "the normal window not to see it, got \(outside ?? "nothing")")

        NSApp.windows.first { $0.title == "Janela anônima" }?.close()
        try await waitFor(seconds: 10, "the private pages to close") { hidden.pages.liveViews.isEmpty }
        try await Task.sleep(nanoseconds: 2_000_000_000)
        try expect(!files(with: "example.com").isEmpty, "to find the normal page on disk")
        let traces = files(with: Self.secret)
        try expect(traces.isEmpty, "no traces of the private page, found \(traces)")
        return "private window: own data, menus follow it, no traces on disk"
    }

    private func expect(_ ok: Bool, _ what: String) throws {
        if !ok { throw Unexpected(what: what) }
    }

    private func chooseMenuItem(_ title: String) throws {
        for menu in (NSApp.mainMenu?.items ?? []).compactMap(\.submenu) {
            menu.update()
            if let i = menu.items.firstIndex(where: { $0.title == title }) {
                menu.performActionForItem(at: i)
                return
            }
        }
        throw Unexpected(what: "a menu item called \(title)")
    }

    /// Files of this profile, and of this app in ~/Library, that contain a text.
    private func files(with text: String) -> [String] {
        let library = FileManager.default.urls(for: .libraryDirectory, in: .userDomainMask)[0]
        let app = Bundle.main.bundleIdentifier ?? "DogBrowser"
        let folders = [model.dataDir] + ["WebKit", "Caches", "HTTPStorages", "Saved Application State"].flatMap { name in
            ((try? FileManager.default.contentsOfDirectory(at: library.appendingPathComponent(name), includingPropertiesForKeys: nil)) ?? [])
                .filter { $0.lastPathComponent.hasPrefix(app) }
        }
        let bytes = Data(text.utf8)
        return folders.flatMap { folder -> [String] in
            let all = FileManager.default.enumerator(at: folder, includingPropertiesForKeys: nil)?.allObjects as? [URL] ?? []
            return all.filter { (try? Data(contentsOf: $0))?.range(of: bytes) != nil }.map(\.path)
        }
    }
}

struct Unexpected: Error, CustomStringConvertible {
    let what: String
    var description: String { "expected \(what)" }
}

struct Timeout: Error, CustomStringConvertible {
    let what: String
    var description: String { "timed out waiting for \(what)" }
}

@MainActor
func waitFor(seconds: Double, _ what: String, _ condition: () -> Bool) async throws {
    let deadline = Date().addingTimeInterval(seconds)
    while !condition() {
        if Date() > deadline { throw Timeout(what: what) }
        try await Task.sleep(nanoseconds: 250_000_000)
    }
}

/// `--screenshots <dir>`: a demo tree in a few themes, captured with screencapture, for the PR and the README.
@MainActor
struct ScreenshotTour {
    let model: BrowserModel
    let dir: String

    func run() {
        Task { @MainActor in
            try? FileManager.default.createDirectory(atPath: dir, withIntermediateDirectories: true)
            var notes: [String] = []
            let t = model.trails
            let head = t.ensureTrailhead()
            t.rename(head.id, "Pesquisa: cães caramelo")
            let wiki = t.addChildPage(parentId: head.id, url: "https://pt.wikipedia.org/wiki/Vira-lata_caramelo")
            _ = t.addChildPage(parentId: wiki.id, url: "https://pt.wikipedia.org/wiki/C%C3%A3o")
            _ = t.addChildPage(parentId: wiki.id, url: "https://example.com/")
            let work = t.createTrailhead(title: "Trabalho")
            _ = t.addChildPage(parentId: work.id, url: "https://github.com/mtgr18977/DogBrowser")
            _ = t.addChildPage(parentId: work.id, url: "https://developer.apple.com/documentation/webkit")
            model.expanded = Set(t.all.map(\.id))
            model.rebuildRows()
            // Load each page once so titles and icons fill in.
            for page in t.openPagesInTreeOrder() {
                model.select(page.id)
                try? await waitFor(seconds: 20, "page") { model.pages.liveViews[page.id]?.isLoading == false }
            }
            model.select(wiki.id)
            try? await Task.sleep(nanoseconds: 3_000_000_000)
            NSApp.windows.first { $0.isVisible && $0.canBecomeMain }?.setFrame(NSRect(x: 40, y: 40, width: 1440, height: 900), display: true)

            let shots: [(String, ThemeMode, String)] = [
                ("1-claro-caramelo", .light, "caramelo"),
                ("2-escuro-caramelo", .dark, "caramelo"),
                ("3-escuro-floresta", .dark, "floresta"),
                ("4-claro-oceano", .light, "oceano"),
            ]
            for (name, theme, accent) in shots {
                var a = model.appearance
                a.theme = theme
                a.accentId = accent
                model.setAppearance(a)
                try? await Task.sleep(nanoseconds: 1_500_000_000)
                notes.append(capture(name))
            }
            model.toggleReader()
            try? await waitFor(seconds: 10, "reader") { model.readerOpen }
            try? await Task.sleep(nanoseconds: 1_000_000_000)
            notes.append(capture("5-leitura"))
            model.toggleReader()
            model.openFind()
            model.findText = "caramelo"
            model.findNext()
            try? await Task.sleep(nanoseconds: 1_500_000_000)
            notes.append(capture("6-procurar"))
            try? notes.joined(separator: "\n").write(toFile: dir + "/notas.txt", atomically: true, encoding: .utf8)
            exit(0)
        }
    }

    private func capture(_ name: String) -> String {
        guard let window = NSApp.windows.first(where: { $0.isVisible && $0.canBecomeMain }) else { return "\(name): no window" }
        let path = "\(dir)/\(name).png"
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/sbin/screencapture")
        p.arguments = ["-x", "-o", "-l", String(window.windowNumber), path]
        do {
            try p.run()
            p.waitUntilExit()
        } catch {
            return "\(name): \(error)"
        }
        return "\(name): exit \(p.terminationStatus), exists \(FileManager.default.fileExists(atPath: path))"
    }
}
