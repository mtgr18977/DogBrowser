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
                // The rows the sidebar shows.
                log.append("sidebar: " + model.rows.map { String(repeating: "  ", count: $0.depth) + $0.title }.joined(separator: " | "))
                finish(true, "farejada with \(model.trails.count) nodes")
            } catch {
                finish(false, "\(error)")
            }
        }
    }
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
