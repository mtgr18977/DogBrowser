import AppKit
import DogCore
import WebKit

/// `--smoke-test <file>`: proves the real app works end to end on a CI Mac. It types an address,
/// waits for the page, clicks a link through the injected page script and checks that the link
/// became a child page in the Farejadas tree, then writes "ok ..." or "fail ..." and quits.
@MainActor
struct SmokeTest {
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
