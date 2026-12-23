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
                if let dmg = LaunchOptions.value(after: "--install-update") {
                    try await installUpdate(URL(fileURLWithPath: dmg))
                    finish(true, "update installed")
                }
                if LaunchOptions.value(after: "--profile") != nil { finish(true, try await visitAsProfile()) }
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
                if let server = LaunchOptions.value(after: "--smoke-server") { try await checkDownloads(server, log: &log) }
                try await checkConfLink(log: &log)
                try await checkProfiles(log: &log)
                try await checkAdblock(log: &log)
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
        // The match has to stay selected after the box takes the focus, however long that takes here.
        var selected: String?
        for _ in 0..<20 where selected != "varanda" {
            try await Task.sleep(nanoseconds: 500_000_000)
            selected = try await wv.evaluateJavaScript("getSelection().toString()") as? String
        }
        try await Task.sleep(nanoseconds: 1_000_000_000)
        selected = try await wv.evaluateJavaScript("getSelection().toString()") as? String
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

extension SmokeTest {
    /// Replaces this very app with the one in the .dmg and opens it, as "Atualizar" does after the download.
    private func installUpdate(_ dmg: URL) async throws {
        let app = Bundle.main.bundleURL
        guard AppInstaller.canReplace(app), let version = LaunchOptions.value(after: "--version").flatMap({ AppVersion($0) }) else {
            throw Failed(what: "\(app.path) cannot be replaced")
        }
        do {
            try await AppInstaller.install(dmg, version: AppVersion("9.9.9")!, over: app)
            throw Failed(what: "a .dmg of another version was installed")
        } catch is UpdateError {}
        try await AppInstaller.install(dmg, version: version, over: app)
        AppInstaller.reopenAfterQuit(app, arguments: [])
    }

    /// Downloads a file from a slow server, pausing in the middle.
    private func checkDownloads(_ server: String, log: inout [String]) async throws {
        let downloads = model.downloads
        let page = model.currentId
        model.navigate(typed: server + "/dog-ci.bin")
        try await waitFor(seconds: 20, "the download to start") { (downloads.items.first?.receivedBytes ?? 0) > 500_000 }
        let id = downloads.items[0].id
        downloads.pause(id)
        try await waitFor(seconds: 10, "the download to pause") { downloads.canResume(id) }
        log.append("paused at \(downloads.items[0].receivedBytes) of \(downloads.items[0].totalBytes)")
        downloads.resume(id)
        try await waitFor(seconds: 30, "the download to finish") { !downloads.items[0].state.isActive }
        let item = downloads.items[0]
        guard item.state == .completed, item.totalBytes == 6_291_456 else { throw Failed(what: "download: \(item)") }
        let data = try Data(contentsOf: URL(fileURLWithPath: item.path))
        guard data.indices.allSatisfy({ data[$0] == UInt8(($0 % 262_144) * 7 % 251) }) else { throw Failed(what: "the resumed file is damaged") }
        let quarantine = try URL(fileURLWithPath: item.path).resourceValues(forKeys: [.quarantinePropertiesKey]).quarantineProperties
        guard quarantine != nil else { throw Failed(what: "the file is not marked as downloaded") }

        downloads.panelVisible = false
        downloads.retry(id)
        try await waitFor(seconds: 20, "the second download to start") { downloads.items.first.map { $0.state == .inProgress && $0.receivedBytes > 0 } ?? false }
        let second = downloads.items[0]
        guard second.path != item.path else { throw Failed(what: "the second download overwrote the first") }
        downloads.cancel(second.id)
        try await waitFor(seconds: 10, "the cancelled part to be deleted") { !FileManager.default.fileExists(atPath: second.path) }
        downloads.clearFinished()
        guard downloads.items.isEmpty, FileManager.default.fileExists(atPath: item.path) else { throw Failed(what: "clearing the list") }
        downloads.panelVisible = false
        if let empty = model.currentId, empty != page { model.close(empty) }
        page.map(model.select)
        log.append("downloads: ok (pause, resume, cancel)")
    }
}

extension SmokeTest {
    /// WebKit blocks an ad and tells the app; YouTube's page loses its ads and nothing else.
    private func checkAdblock(log: inout [String]) async throws {
        let adblock = model.adblock
        try await waitFor(seconds: 90, "the filter lists") { adblock.ruleList != nil && adblock.youTubeScriptInUse != nil }
        guard let wv = model.pages.shownView else { throw Failed(what: "no page is shown") }
        wv.loadHTMLString(#"<title>Notícias</title><script src="https://pagead2.googlesyndication.com/pagead/js/adsbygoogle.js"></script>"#,
                          baseURL: URL(string: "https://news.example.org/"))
        try await waitFor(seconds: 20, "the counter of blocked items") { model.blockedCount > 0 }
        let blocked = model.blockedCount

        let video = #"{"adPlacements":[{"ad":1}],"playerAds":[{"ad":1}],"adSlots":[{"ad":1}],"videoDetails":{"title":"Caramelo"}}"#
        for host in ["www.youtube.com", "www.youtube-nocookie.com"] {
            wv.loadHTMLString("<title>Vídeo</title><script>var ytInitialPlayerResponse = \(video);</script>", baseURL: URL(string: "https://\(host)/watch?v=x"))
            try await Task.sleep(nanoseconds: 500_000_000)
            try await waitFor(seconds: 20, "the YouTube page") { !wv.isLoading && wv.url?.host == host }
            let left = try await wv.evaluateJavaScript("""
                [ytInitialPlayerResponse.adPlacements, ytInitialPlayerResponse.playerAds, ytInitialPlayerResponse.adSlots].filter(x => x !== undefined).length
                    + ' ' + ytInitialPlayerResponse.videoDetails.title
                """) as? String
            guard left == "0 Caramelo" else { throw Failed(what: "\(host) kept its ads: \(left ?? "nothing")") }
        }
        log.append("ad blocker: ok (\(blocked) blocked and counted, YouTube without ads)")
    }

    /// The linked .conf changes with the settings, and the settings with it.
    private func checkConfLink(log: inout [String]) async throws {
        let file = model.dataDir.appendingPathComponent("conf/dog.conf")
        try FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        _ = try model.conf.link(to: file)
        func text() -> String { (try? String(contentsOf: file, encoding: .utf8)) ?? "" }
        var look = model.appearance
        look.accentId = "floresta"
        model.setAppearance(look)
        try await waitFor(seconds: 10, "the .conf to be written") { text().contains("destaque = floresta") }
        try await Task.sleep(nanoseconds: 1_000_000_000)
        try text().replacingOccurrences(of: "destaque = floresta", with: "destaque = oceano").write(to: file, atomically: true, encoding: .utf8)
        try await waitFor(seconds: 10, "the .conf to be read") { model.appearance.accentId == "oceano" }
        model.conf.unlink()
        look.accentId = "caramelo"
        model.setAppearance(look)
        try await Task.sleep(nanoseconds: 1_500_000_000)
        guard text().contains("destaque = oceano") else { throw Failed(what: "an unlinked .conf was written") }
        log.append("linked .conf: ok")
    }

    private static let mark = "perfil=pessoal"

    /// Opens another profile in its own process, which reports what it sees, and deletes it.
    private func checkProfiles(log: inout [String]) async throws {
        guard ProcessInfo.processInfo.isOperatingSystemAtLeast(.init(majorVersion: 14, minorVersion: 0, patchVersion: 0)) else { return }
        guard let wv = model.pages.shownView else { throw Failed(what: "no page to write a cookie") }
        let written = try await wv.evaluateJavaScript("document.cookie = '\(Self.mark);max-age=9999;path=/'; document.cookie") as? String ?? ""
        guard let host = wv.url?.host, written.contains(Self.mark) else { throw Failed(what: "the cookie was not written: \(written)") }
        let address = "https://\(host)/"

        let work = try model.profiles.create(name: "Trabalho", emoji: "💼")
        let folder = model.profiles.registry.directory(of: work)
        let report = output + ".perfil"
        let before = model.trails.count
        model.profiles.open(work, extra: ["--smoke-test", report, "--visit", address])
        try await waitFor(seconds: 60, "the profile's folder") { FileManager.default.fileExists(atPath: folder.appendingPathComponent("dog.db").path) }
        do {
            try await model.profiles.delete(work)
            throw Failed(what: "an open profile was deleted")
        } catch is UpdateError {}
        try await waitFor(seconds: 90, "the profile's report") { FileManager.default.fileExists(atPath: report) }
        let text = try String(contentsOfFile: report, encoding: .utf8)
        log.append("profile window: " + text.trimmingCharacters(in: .whitespacesAndNewlines))
        guard text.hasPrefix("ok ") else { throw Failed(what: "the profile window") }
        try await waitFor(seconds: 20, "the link forwarded by the profile") { model.trails.count == before + 1 && model.pageUrl.contains("de-outro-app") }

        var failure: Error?
        for _ in 0..<20 { // its process may still be closing
            do {
                try await model.profiles.delete(work)
                failure = nil
                break
            } catch {
                failure = error
                try await Task.sleep(nanoseconds: 500_000_000)
            }
        }
        if let failure { throw failure }
        guard !FileManager.default.fileExists(atPath: folder.path), model.profiles.all.count == 1 else { throw Failed(what: "the profile is still there") }
        log.append("profiles: ok (own process and cookies, links go to the default one, deleted)")
    }

    /// Runs in the other profile's process: its tree is empty, it does not see the first one's cookie, and it hands links on.
    private func visitAsProfile() async throws -> String {
        guard !model.profiles.current.isDefault, model.trails.openPagesInTreeOrder().isEmpty else { throw Failed(what: "the profile is not a clean one") }
        model.navigate(typed: LaunchOptions.value(after: "--visit") ?? "")
        guard let page = model.currentNode, let wv = model.pages.liveViews[page.id] else { throw Failed(what: "no page") }
        try await waitFor(seconds: 45, "the page in the profile") { !wv.isLoading && wv.url != nil }
        let cookies = try await wv.evaluateJavaScript("document.cookie + ';mine=1'") as? String ?? "?"
        guard !cookies.contains(Self.mark), cookies.contains("mine=1") else { throw Failed(what: "cookies of the profile: \(cookies)") }
        model.profiles.openFromAnotherApp(URL(string: "https://example.com/?de-outro-app")!, in: model)
        try await Task.sleep(nanoseconds: 1_000_000_000)
        return "\(model.profiles.windowTitle), own cookies"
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
