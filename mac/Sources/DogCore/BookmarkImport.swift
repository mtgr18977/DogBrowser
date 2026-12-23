import Foundation

/// A bookmark, or a folder of them when `url` is nil.
public struct Bookmark: Equatable {
    public var title: String
    public var url: String?
    public var children: [Bookmark] = []

    public var linkCount: Int { url == nil ? children.reduce(0) { $0 + $1.linkCount } : 1 }
}

/// A browser profile on this Mac that has a bookmarks file.
public struct BookmarkSource: Identifiable, Equatable {
    public let browser: String
    public let profile: String
    public let file: URL
    public var id: String { file.path }
    public var displayName: String { "\(browser) (\(profile))" }
}

/// Reads bookmarks from Chromium browsers and from the HTML file every browser exports, and copies
/// them into a new farejada. Same rules as the Windows BookmarkImport.
public enum BookmarkImport {
    public enum ReadError: Error { case notBookmarks }

    private static let browsers = [
        ("Google Chrome", "Google/Chrome"), ("Microsoft Edge", "Microsoft Edge"), ("Brave", "BraveSoftware/Brave-Browser"),
        ("Vivaldi", "Vivaldi"), ("Arc", "Arc/User Data"), ("Chromium", "Chromium"),
    ]

    /// The profiles of Chromium browsers under ~/Library/Application Support.
    /// Safari is not here: macOS keeps its file closed to other apps, so it goes through the exported HTML.
    public static func findSources(
        in appSupport: URL = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
    ) -> [BookmarkSource] {
        browsers.flatMap { browser, folder -> [BookmarkSource] in
            let root = appSupport.appendingPathComponent(folder)
            let names = profileNames(root.appendingPathComponent("Local State"))
            let dirs = ((try? FileManager.default.contentsOfDirectory(atPath: root.path)) ?? [])
                .filter { $0 == "Default" || $0.hasPrefix("Profile ") }
                .sorted { ($0 == "Default" ? "" : $0) < ($1 == "Default" ? "" : $1) }
            return dirs.compactMap { dir in
                let file = root.appendingPathComponent(dir).appendingPathComponent("Bookmarks")
                guard FileManager.default.fileExists(atPath: file.path) else { return nil }
                return BookmarkSource(browser: browser, profile: names[dir] ?? dir, file: file)
            }
        }
    }

    private static func profileNames(_ localState: URL) -> [String: String] {
        guard let data = try? Data(contentsOf: localState),
              let root = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any],
              let cache = (root["profile"] as? [String: Any])?["info_cache"] as? [String: Any] else { return [:] }
        return cache.compactMapValues { info in
            guard let name = (info as? [String: Any])?["name"] as? String, !name.isEmpty else { return nil }
            return name
        }
    }

    /// Reads either a Chromium "Bookmarks" file or an exported HTML file.
    public static func parse(_ data: Data) throws -> [Bookmark] {
        let text = String(decoding: data, as: UTF8.self)
        return text.trimmingCharacters(in: .whitespacesAndNewlines).hasPrefix("{") ? try parseChromium(data) : parseHtml(text)
    }

    /// The top-level folders (bar, other, mobile) of a Chromium "Bookmarks" file.
    static func parseChromium(_ data: Data) throws -> [Bookmark] {
        guard let doc = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any],
              let roots = doc["roots"] as? [String: Any] else { throw ReadError.notBookmarks }
        return [("bookmark_bar", "Barra de favoritos"), ("other", "Outros favoritos"), ("synced", "Favoritos do celular")].compactMap { key, title in
            guard let node = roots[key] as? [String: Any], var folder = chromiumNode(node) else { return nil }
            folder.title = title
            return folder
        }
    }

    /// Nil for what is not worth importing: empty folders and internal addresses (chrome://...).
    private static func chromiumNode(_ node: [String: Any]) -> Bookmark? {
        let title = node["name"] as? String ?? ""
        if node["type"] as? String == "url" {
            guard let url = node["url"] as? String, UrlSafety.isWeb(url) else { return nil }
            return Bookmark(title: title, url: url)
        }
        let children = (node["children"] as? [[String: Any]] ?? []).compactMap(chromiumNode)
        return children.isEmpty ? nil : Bookmark(title: title, url: nil, children: children)
    }

    private static let token = try! NSRegularExpression(
        pattern: #"<DT>\s*<H3[^>]*>(.*?)</H3>|<A\s[^>]*?HREF="([^"]*)"[^>]*>(.*?)</A>|(<DL[^>]*>)|(</DL>)"#,
        options: [.caseInsensitive, .dotMatchesLineSeparators])

    /// The Netscape bookmark HTML that Chrome, Edge, Firefox and Safari export.
    static func parseHtml(_ html: String) -> [Bookmark] {
        var open: [(title: String, items: [Bookmark])] = []
        var current: [Bookmark] = []
        var folderName: String?
        for m in token.matches(in: html, range: NSRange(html.startIndex..., in: html)) {
            func group(_ i: Int) -> String? { Range(m.range(at: i), in: html).map { String(html[$0]) } }
            if let folder = group(1) {
                folderName = plainText(folder)
            } else if let href = group(2) {
                let url = decodeEntities(href)
                if UrlSafety.isWeb(url) { current.append(Bookmark(title: plainText(group(3) ?? ""), url: url)) }
            } else if group(4) != nil {
                open.append((folderName ?? "", current))
                current = []
                folderName = nil
            } else if let (title, items) = open.popLast() {
                let inside = current
                current = items
                if open.isEmpty && title.isEmpty {
                    current += inside // the outermost <DL> is the file itself, not a folder
                } else if !inside.isEmpty {
                    current.append(Bookmark(title: title, url: nil, children: inside))
                }
            }
        }
        return current
    }

    private static func plainText(_ html: String) -> String {
        decodeEntities(html.replacingOccurrences(of: "<[^>]+>", with: "", options: .regularExpression)).trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private static let entity = try! NSRegularExpression(pattern: "&(?:#(\\d{1,7})|#[xX]([0-9a-fA-F]{1,6})|(amp|lt|gt|quot|apos|nbsp));")
    private static let namedEntities = ["amp": "&", "lt": "<", "gt": ">", "quot": "\"", "apos": "'", "nbsp": "\u{A0}"]

    /// The entities browsers write in this file: they escape & < > " ' and leave every other letter as it is.
    static func decodeEntities(_ s: String) -> String {
        var out = "", rest = s.startIndex
        for m in entity.matches(in: s, range: NSRange(s.startIndex..., in: s)) {
            guard let whole = Range(m.range, in: s) else { continue }
            func group(_ i: Int) -> String? { Range(m.range(at: i), in: s).map { String(s[$0]) } }
            let code = group(1).flatMap { UInt32($0) } ?? group(2).flatMap { UInt32($0, radix: 16) }
            let decoded = group(3).flatMap { namedEntities[$0] } ?? code.flatMap(Unicode.Scalar.init).map { String($0) }
            out += s[rest..<whole.lowerBound] + (decoded ?? String(s[whole]))
            rest = whole.upperBound
        }
        return out + s[rest...]
    }

    /// Copies the bookmarks into a new farejada. Nil when there was no link to import.
    public static func importInto(_ store: TrailStore, _ bookmarks: [Bookmark], title: String) -> TrailNode? {
        guard bookmarks.contains(where: { $0.linkCount > 0 }) else { return nil }
        let head = store.createTrailhead(title: title)
        func add(_ items: [Bookmark], to parent: Int64) {
            for b in items {
                if let url = b.url {
                    store.addChildPage(parentId: parent, url: url, title: b.title)
                } else if b.linkCount > 0 {
                    add(b.children, to: store.createFolder(title: b.title.isEmpty ? "Pasta" : b.title, parentId: parent).id)
                }
            }
        }
        // A single top-level folder (only the bookmarks bar, say) needs no extra level.
        let single = bookmarks.count == 1 && bookmarks[0].url == nil
        add(single ? bookmarks[0].children : bookmarks, to: head.id)
        return head
    }
}
