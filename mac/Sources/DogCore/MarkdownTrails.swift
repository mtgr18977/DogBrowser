import Foundation

/// Copies a subtree as a nested Markdown list and turns such lists back into pages and folders.
/// Same format as the Windows MarkdownTrails.
public enum MarkdownTrails {
    public static func export(_ store: TrailStore, _ rootId: Int64) -> String {
        guard let root = store.get(rootId) else { return "" }
        var out = ""
        func write(_ node: TrailNode, _ depth: Int) {
            out += String(repeating: "  ", count: depth) + "- "
            let title = node.displayTitle.replacingOccurrences(of: "[", with: "\\[").replacingOccurrences(of: "]", with: "\\]")
            if let url = node.url, !url.isEmpty {
                out += "[\(title)](\(url.replacingOccurrences(of: ")", with: "%29").replacingOccurrences(of: " ", with: "%20")))"
            } else {
                out += title
            }
            out += "\n"
            for child in store.children(of: node.id) { write(child, depth + 1) }
        }
        write(root, 0)
        return out
    }

    private static let listItem = try! NSRegularExpression(pattern: #"^([ \t]*)(?:[-*+]|\d+[.)])\s+(?:\[[ xX]\]\s+)?(.+)$"#)
    private static let link = try! NSRegularExpression(pattern: #"^\[((?:\\.|[^\]\\])*)\]\(([^)\s]+)\)"#)

    /// Imports a nested list under `parentId`. Items with a web link become pages, the others folders.
    /// Returns the nodes created at the top level; lines that are not list items are skipped.
    @discardableResult
    public static func importList(_ store: TrailStore, into parentId: Int64, _ markdown: String) -> [TrailNode] {
        var top: [TrailNode] = []
        var path: [(indent: Int, id: Int64)] = []
        for line in markdown.replacingOccurrences(of: "\r\n", with: "\n").components(separatedBy: "\n") {
            guard let item = groups(listItem, line) else { continue }
            let indent = item[0].replacingOccurrences(of: "\t", with: "    ").count
            let text = item[1].trimmingCharacters(in: .whitespaces)
            while let last = path.last, last.indent >= indent { path.removeLast() }
            let parent = path.last?.id ?? parentId

            let node: TrailNode
            if let found = groups(link, text) {
                let title = unescape(found[0])
                // [title](file:...) or javascript: keeps the title, not the address.
                node = UrlSafety.isWeb(found[1])
                    ? store.addChildPage(parentId: parent, url: found[1], title: title)
                    : store.createFolder(title: title, parentId: parent)
            } else if UrlSafety.isWeb(text) {
                node = store.addChildPage(parentId: parent, url: text)
            } else {
                node = store.createFolder(title: unescape(text), parentId: parent)
            }
            if path.isEmpty { top.append(node) }
            path.append((indent, node.id))
        }
        return top
    }

    private static func groups(_ regex: NSRegularExpression, _ text: String) -> [String]? {
        guard let m = regex.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)) else { return nil }
        return (1..<m.numberOfRanges).map { Range(m.range(at: $0), in: text).map { String(text[$0]) } ?? "" }
    }

    private static func unescape(_ s: String) -> String {
        s.replacingOccurrences(of: "\\[", with: "[").replacingOccurrences(of: "\\]", with: "]")
    }
}
