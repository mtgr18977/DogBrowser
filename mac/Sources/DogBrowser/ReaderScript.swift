import DogCore
import Foundation
import WebKit

/// The reading mode: Mozilla's Readability and Dog's reader.js, the same files as on Windows and
/// Linux (src/DogBrowser.App/Browser/Reader). They run only when asked, in a world of their own:
/// the page cannot see them, change them or send messages in their name.
enum ReaderScript {
    static let world = WKContentWorld.world(name: "dog-reader")
    static let handlerName = "dogReader"

    /// build-app.sh copies the scripts into the app; `swift run` reads them from the checkout.
    private static func file(_ name: String) -> String {
        let checkout = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
            .appendingPathComponent("../../../src/DogBrowser.App/Browser/Reader/\(name).js").standardized
        let url = Bundle.main.url(forResource: name, withExtension: "js", subdirectory: "Reader") ?? checkout
        return (try? String(contentsOf: url, encoding: .utf8)) ?? ""
    }

    /// Without F9, which is not the shortcut here, and without the blur under the top bar, which WebKit draws with stray marks.
    private static let reader = file("reader")
        .replacingOccurrences(of: "(Esc ou F9)", with: "(Esc)")
        .replacingOccurrences(of: "backdrop-filter: blur(8px);", with: "")

    // reader.js talks to WebView2's window.chrome.webview, so it gets one here.
    private static let install = """
        if (!window.__dogReader) {
        window.chrome = { webview: { postMessage: (m) => window.webkit.messageHandlers.\(handlerName).postMessage(m) } };
        const Readability = (function () { const module = undefined;
        \(file("Readability"))
        return Readability; })();
        window.__dogReader = (function (Readability) {
        \(reader)
        })(Readability);
        }
        """

    /// Whether the page looks like an article (Readability's quick check): true or false.
    static let isReadable = """
        (() => { try { const module = undefined;
        \(file("Readability-readerable"))
        return isProbablyReaderable(document); } catch (e) { return false; } })()
        """

    /// Opens the reading view, or closes it. Returns "opened", "closed" or "failed".
    static func toggle(_ config: String) -> String { "(() => {\n\(install)\nreturn window.__dogReader.toggle(\(config)); })()" }

    /// New colors or choices for an open reading view.
    static func update(_ config: String) -> String { "window.__dogReader ? window.__dogReader.update(\(config)) : 'closed'" }
}
