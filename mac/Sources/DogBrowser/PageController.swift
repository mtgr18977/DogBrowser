import AppKit
import CoreServices
import DogCore
import WebKit

/// A web view that knows which page of the tree it shows.
final class DogWebView: WKWebView {
    var nodeId: Int64 = 0
    var readerOpen = false
    /// Readability's quick check of the loaded page: the book button is brighter on articles.
    var looksReadable = false
}

/// Avoids the retain cycle WKUserContentController would create with its handler.
final class WeakScriptHandler: NSObject, WKScriptMessageHandler {
    weak var target: WKScriptMessageHandler?
    init(_ target: WKScriptMessageHandler) { self.target = target }
    func userContentController(_ c: WKUserContentController, didReceive message: WKScriptMessage) {
        target?.userContentController(c, didReceive: message)
    }
}

/// Owns the web views: one per open page, created when the page is first shown and kept in an
/// LRU pool (like the Windows LruPool), so a big tree does not keep hundreds of pages alive.
@MainActor
final class PageController: NSObject, WKNavigationDelegate, WKUIDelegate, WKScriptMessageHandler, WKDownloadDelegate {
    static let maxLive = 12
    /// Looks like Safari, so sites (Google sign-in in particular) do not treat it as an embedded web view.
    static let applicationName = "Version/18.2 Safari/605.1.15"

    unowned let model: BrowserModel
    private(set) var liveViews: [Int64: DogWebView] = [:]
    private var lru: [Int64] = []
    private var observations: [Int64: [NSKeyValueObservation]] = [:]
    private var downloads = Set<WKDownload>()
    private var popups: [PopupWindowController] = []
    private var downloadTargets: [ObjectIdentifier: URL] = [:]
    private let linkLimiter = LinkLimiter(count: 8, per: 3)

    /// The view the window shows; the container swaps it in.
    var shownView: DogWebView?

    init(model: BrowserModel) { self.model = model }

    // MARK: pool

    func show(_ node: TrailNode) {
        let wv = liveViews[node.id] ?? create(node)
        touch(node.id)
        shownView = wv
        model.objectWillChange.send()
    }

    private func touch(_ id: Int64) {
        lru.removeAll { $0 == id }
        lru.append(id)
        while lru.count > Self.maxLive, let oldest = lru.first, oldest != model.currentId {
            drop(oldest)
        }
    }

    func drop(_ id: Int64) {
        lru.removeAll { $0 == id }
        observations[id] = nil
        guard let wv = liveViews.removeValue(forKey: id) else { return }
        dialogStates[ObjectIdentifier(wv)] = nil
        wv.stopLoading()
        wv.configuration.userContentController.removeAllScriptMessageHandlers()
        wv.navigationDelegate = nil
        wv.uiDelegate = nil
        wv.removeFromSuperview()
        if shownView === wv { shownView = nil }
    }

    /// Every page and login window, when a private window closes.
    func closeAll() {
        for popup in popups { popup.close() }
        for id in Array(liveViews.keys) { drop(id) }
    }

    private func makeConfiguration() -> WKWebViewConfiguration {
        let config = WKWebViewConfiguration()
        config.websiteDataStore = model.websiteData
        config.applicationNameForUserAgent = Self.applicationName
        config.preferences.isElementFullscreenEnabled = true
        // Like Safari: window.open only from a click or key, so a page cannot open windows in a loop.
        config.preferences.javaScriptCanOpenWindowsAutomatically = false
        config.mediaTypesRequiringUserActionForPlayback = []
        let ucc = WKUserContentController()
        addUserScripts(to: ucc)
        ucc.add(WeakScriptHandler(self), name: "dog")
        ucc.add(WeakScriptHandler(self), contentWorld: ReaderScript.world, name: ReaderScript.handlerName)
        config.userContentController = ucc
        return config
    }

    private func addUserScripts(to ucc: WKUserContentController) {
        ucc.addUserScript(WKUserScript(source: PageScript.source(linksInPlace: model.sites.linksInPlaceDomains),
                                       injectionTime: .atDocumentStart, forMainFrameOnly: true))
        if model.youtubeH264 {
            ucc.addUserScript(WKUserScript(source: PageScript.youtubeH264, injectionTime: .atDocumentStart, forMainFrameOnly: false))
        }
    }

    private func create(_ node: TrailNode) -> DogWebView {
        let config = makeConfiguration()
        let wv = DogWebView(frame: .zero, configuration: config)
        configure(wv, nodeId: node.id)
        model.adblock.apply(to: config.userContentController, url: node.url)
        if let s = node.url, let url = URL(string: s) {
            wv.load(URLRequest(url: url))
        }
        return wv
    }

    private func configure(_ wv: DogWebView, nodeId: Int64) {
        wv.nodeId = nodeId
        wv.navigationDelegate = self
        wv.uiDelegate = self
        wv.allowsBackForwardNavigationGestures = true
        wv.allowsMagnification = true
        if #available(macOS 13.3, *) { wv.isInspectable = true }
        wv.autoresizingMask = [.width, .height]
        applyAppearance(to: wv)
        liveViews[nodeId] = wv
        observations[nodeId] = [
            wv.observe(\.title, options: [.new]) { [weak self] v, _ in MainActor.assumeIsolated { self?.titleChanged(v as! DogWebView) } },
            wv.observe(\.url, options: [.new]) { [weak self] v, _ in MainActor.assumeIsolated { self?.urlChanged(v as! DogWebView) } },
            wv.observe(\.canGoBack) { [weak self] v, _ in MainActor.assumeIsolated { self?.stateChanged(v as! DogWebView) } },
            wv.observe(\.canGoForward) { [weak self] v, _ in MainActor.assumeIsolated { self?.stateChanged(v as! DogWebView) } },
            wv.observe(\.isLoading) { [weak self] v, _ in MainActor.assumeIsolated { self?.stateChanged(v as! DogWebView) } },
            wv.observe(\.estimatedProgress) { [weak self] v, _ in MainActor.assumeIsolated { self?.stateChanged(v as! DogWebView) } },
        ]
    }

    private func titleChanged(_ wv: DogWebView) {
        guard let title = wv.title, !title.isEmpty, model.trails.get(wv.nodeId) != nil else { return }
        model.trails.updatePage(wv.nodeId, title: title)
        if let u = wv.url?.absoluteString { model.db.updateHistoryTitle(url: u, title: title) }
    }

    private func urlChanged(_ wv: DogWebView) {
        guard let url = wv.url?.absoluteString, url.hasPrefix("http"), model.trails.get(wv.nodeId) != nil else { return }
        model.trails.updatePage(wv.nodeId, url: url)
    }

    private func stateChanged(_ wv: DogWebView) {
        if wv.nodeId == model.currentId { model.refreshPageInfo() }
    }

    /// New site rules: future pages get the new link list; open pages keep theirs until reloaded.
    func siteRulesChanged() {
        for (_, wv) in liveViews {
            let ucc = wv.configuration.userContentController
            ucc.removeAllUserScripts()
            addUserScripts(to: ucc)
            model.adblock.apply(to: ucc, url: wv.url?.absoluteString)
        }
    }

    func adblockChanged() {
        for (_, wv) in liveViews { model.adblock.apply(to: wv.configuration.userContentController, url: wv.url?.absoluteString) }
    }

    func applyAppearance() {
        for (_, wv) in liveViews { applyAppearance(to: wv) }
        refreshReaders()
    }

    // MARK: reading mode

    private var readerConfig: String {
        ReaderSettings.load(model.db.getSetting).config(appIsDark: model.appIsDark, accent: model.appearance.accent)
    }

    func toggleReader(_ wv: DogWebView) {
        wv.evaluateJavaScript(ReaderScript.toggle(readerConfig), in: nil, in: ReaderScript.world) { [weak self, weak wv] result in
            MainActor.assumeIsolated {
                guard let self, let wv else { return }
                if case .success(let state) = result {
                    wv.readerOpen = state as? String == "opened"
                } else {
                    wv.readerOpen = false
                    self.model.showToast("Esta página não abre no modo de leitura.")
                }
                self.stateChanged(wv)
            }
        }
    }

    /// The theme, the accent or the reading choices changed: recolor the open reading views.
    func refreshReaders() {
        for (_, wv) in liveViews where wv.readerOpen {
            wv.evaluateJavaScript(ReaderScript.update(readerConfig), in: nil, in: ReaderScript.world)
        }
    }

    private func readerMessage(_ body: [String: Any], from wv: DogWebView) {
        switch body["type"] as? String {
        case "reader": // closed from inside the page (Esc, the × button)
            wv.readerOpen = body["open"] as? Bool == true
            stateChanged(wv)
        case "reader-prefs" where wv.readerOpen:
            ReaderSettings { name in body[name].map { "\($0)" } }.save { model.db.setSetting($0, $1) }
            refreshReaders()
            model.sync.schedulePush()
        default:
            break
        }
    }

    /// "Sites follow the theme": the page sees the app's light/dark; otherwise the system's.
    private func applyAppearance(to wv: WKWebView) {
        if model.appearance.pagesFollowTheme {
            wv.appearance = nil
        } else {
            let systemDark = UserDefaults.standard.string(forKey: "AppleInterfaceStyle") == "Dark"
            wv.appearance = NSAppearance(named: systemDark ? .darkAqua : .aqua)
        }
    }

    // MARK: messages from the page script

    func userContentController(_ c: WKUserContentController, didReceive message: WKScriptMessage) {
        // Only the page itself (our script runs in the main frame), never an ad in an iframe.
        guard message.frameInfo.isMainFrame, let body = message.body as? [String: Any], let type = body["type"] as? String,
              let wv = message.webView as? DogWebView else { return }
        if message.name == ReaderScript.handlerName {
            readerMessage(body, from: wv)
            return
        }
        switch type {
        case "link":
            // Any script on the page can post this, not only our click handler: web addresses
            // only, and not a flood of them (a page must not fill the tree).
            guard let url = body["url"] as? String, UrlSafety.isWeb(url), linkLimiter.take(wv.nodeId) else { return }
            var mods: LinkModifiers = []
            if body["command"] as? Bool == true { mods.insert(.command) }
            if body["shift"] as? Bool == true { mods.insert(.shift) }
            if body["option"] as? Bool == true { mods.insert(.option) }
            openLink(url, from: wv, modifiers: mods)
        case "favicon":
            // The sidebar downloads icons outside the page, through a cache on disk: not from a private window.
            if !model.isPrivate, let url = body["url"] as? String, UrlSafety.isWeb(url), model.trails.get(wv.nodeId) != nil {
                model.trails.updatePage(wv.nodeId, faviconUrl: url)
            }
        default:
            break
        }
    }

    /// A link click: a new page in the tree (child, or sibling with Shift), or the page that is
    /// already open. Cmd-click opens it without leaving the current page.
    func openLink(_ url: String, from wv: DogWebView, modifiers: LinkModifiers) {
        guard UrlSafety.isWeb(url) else { return }
        let decision = model.router.decide(NavigationRequest(targetUrl: url, sourceNodeId: wv.nodeId, origin: .linkClick, modifiers: modifiers))
        if decision.action == .stayInPage {
            if let u = URL(string: url) { wv.load(URLRequest(url: u)) }
            return
        }
        guard let node = model.router.apply(decision) else { return }
        if modifiers.contains(.command) {
            if liveViews[node.id] == nil { _ = create(node) } // starts loading in the background
            model.showToast("Aberta em segundo plano: \(node.displayTitle)")
        } else {
            model.select(node.id)
        }
    }

    // MARK: navigation

    func webView(_ webView: WKWebView, decidePolicyFor action: WKNavigationAction, preferences: WKWebpagePreferences,
                 decisionHandler: @escaping (WKNavigationActionPolicy, WKWebpagePreferences) -> Void) {
        if action.shouldPerformDownload {
            decisionHandler(.download, preferences)
            return
        }
        // Cmd-click or middle click on a link the page script did not see (the page handled the click).
        if action.navigationType == .linkActivated, action.targetFrame?.isMainFrame == true,
           action.modifierFlags.contains(.command) || action.buttonNumber == 2,
           let wv = webView as? DogWebView, let url = action.request.url?.absoluteString, url.hasPrefix("http") {
            decisionHandler(.cancel, preferences)
            var mods: LinkModifiers = [.command]
            if action.modifierFlags.contains(.shift) { mods.insert(.shift) }
            openLink(url, from: wv, modifiers: mods)
            return
        }
        if action.targetFrame?.isMainFrame == true {
            model.adblock.apply(to: webView.configuration.userContentController, url: action.request.url?.absoluteString)
        }
        if let url = action.request.url, UrlSafety.isExternalApp(url.absoluteString) {
            // mailto:, zoommtg:, etc.: hand over to the system, but only from the page itself
            // and after asking, as Safari does. An ad in an iframe opens nothing.
            decisionHandler(.cancel, preferences)
            if action.targetFrame?.isMainFrame != false { askToOpenExternally(url, from: webView) }
            return
        }
        decisionHandler(.allow, preferences)
    }

    func webView(_ webView: WKWebView, decidePolicyFor response: WKNavigationResponse, decisionHandler: @escaping (WKNavigationResponsePolicy) -> Void) {
        if !response.canShowMIMEType {
            decisionHandler(.download)
            return
        }
        if let http = response.response as? HTTPURLResponse,
           let disposition = http.value(forHTTPHeaderField: "Content-Disposition"), disposition.lowercased().hasPrefix("attachment") {
            decisionHandler(.download)
            return
        }
        decisionHandler(.allow)
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        guard let wv = webView as? DogWebView, let url = wv.url?.absoluteString, url.hasPrefix("http") else { return }
        model.db.addVisit(url: url, title: wv.title ?? "")
        model.trails.updatePage(wv.nodeId, url: url, title: (wv.title?.isEmpty == false) ? wv.title : nil)
        wv.evaluateJavaScript(ReaderScript.isReadable, in: nil, in: ReaderScript.world) { [weak self, weak wv] result in
            MainActor.assumeIsolated {
                guard let self, let wv, case .success(let readable) = result else { return }
                wv.looksReadable = readable as? Bool == true
                self.stateChanged(wv)
            }
        }
    }

    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) {
        let e = error as NSError
        if e.code == NSURLErrorCancelled || (e.domain == "WebKitErrorDomain" && e.code == 102) { return } // frame load interrupted (download)
        let html = """
        <html><head><meta name="color-scheme" content="light dark"><style>
        body{font:15px -apple-system,sans-serif;display:flex;align-items:center;justify-content:center;height:90vh;color:#888}
        div{max-width:460px;text-align:center}h1{font-size:20px;color:CanvasText}
        </style></head><body><div><h1>Não foi possível abrir a página</h1><p>\(e.localizedDescription.replacingOccurrences(of: "<", with: "&lt;"))</p></div></body></html>
        """
        webView.loadHTMLString(html, baseURL: (e.userInfo[NSURLErrorFailingURLErrorKey] as? URL))
    }

    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) {
        webView.reload()
    }

    func webView(_ webView: WKWebView, navigationAction: WKNavigationAction, didBecome download: WKDownload) { startDownload(download) }
    func webView(_ webView: WKWebView, navigationResponse: WKNavigationResponse, didBecome download: WKDownload) { startDownload(download) }

    // MARK: new windows and dialogs

    func webView(_ webView: WKWebView, createWebViewWith configuration: WKWebViewConfiguration, for action: WKNavigationAction,
                 windowFeatures: WKWindowFeatures) -> WKWebView? {
        let source = (webView as? DogWebView)?.nodeId
        let url = action.request.url?.absoluteString ?? ""
        if !UrlSafety.isWebOrBlank(url) {
            // window.open("mailto:...") asks like a link does; file://, javascript: and the like open nothing.
            if let u = action.request.url, UrlSafety.isExternalApp(url) { askToOpenExternally(u, from: webView) }
            return nil
        }
        let hasFeatures = windowFeatures.width != nil || windowFeatures.height != nil || windowFeatures.x != nil || windowFeatures.y != nil
        let decision = model.router.decide(NavigationRequest(targetUrl: url, sourceNodeId: source, origin: .newWindow,
                                                             modifiers: action.modifierFlags.contains(.command) ? [.command] : [],
                                                             hasWindowFeatures: hasFeatures))
        if decision.action == .openPopup {
            // Logins and payments: a real window that keeps window.opener, outside the tree.
            let popup = PopupWindowController(configuration: configuration, features: windowFeatures, controller: self)
            popups.append(popup)
            popup.showWindow(nil)
            return popup.webView
        }
        if let node = model.router.apply(decision) {
            if action.modifierFlags.contains(.command) {
                if liveViews[node.id] == nil { _ = create(node) }
            } else {
                model.select(node.id)
            }
        }
        return nil
    }

    func popupClosed(_ popup: PopupWindowController) { popups.removeAll { $0 === popup } }

    /// "Abrir no Zoom?" before a page hands an address to another app.
    private func askToOpenExternally(_ url: URL, from webView: WKWebView) {
        guard let app = NSWorkspace.shared.urlForApplication(toOpen: url) else {
            model.showToast("Nenhum app no Mac abre endereços \(url.scheme ?? "")")
            return
        }
        let appName = FileManager.default.displayName(atPath: app.path).replacingOccurrences(of: ".app", with: "")
        let alert = NSAlert()
        alert.messageText = "Abrir no \(appName)?"
        alert.informativeText = "\(webView.url?.host ?? "Esta página") quer abrir um endereço \(url.scheme ?? "") no app \(appName)."
        alert.addButton(withTitle: "Abrir")
        alert.addButton(withTitle: "Cancelar")
        if alert.runModal() == .alertFirstButtonReturn { NSWorkspace.shared.open(url) }
    }

    // alert/confirm/prompt are app-modal: a page looping on alert() would lock the whole
    // browser, and reopen the loop on the next start. So, like Safari: only the page on screen
    // may show them, and from the second one there is a box to silence the page until it navigates.
    private struct DialogState { var count = 0; var blocked = false }
    private var dialogStates: [ObjectIdentifier: DialogState] = [:]

    private func runPageDialog(_ alert: NSAlert, for webView: WKWebView, frame: WKFrameInfo) -> NSApplication.ModalResponse? {
        guard webView === shownView || !(webView is DogWebView) else { return nil }
        let key = ObjectIdentifier(webView)
        var state = dialogStates[key] ?? DialogState()
        guard !state.blocked else { return nil }
        state.count += 1
        let host = frame.securityOrigin.host
        alert.messageText = host.isEmpty ? "Esta página diz" : "\(host) diz"
        if state.count > 1 {
            alert.showsSuppressionButton = true
            alert.suppressionButton?.title = "Impedir que esta página mostre mais avisos"
        }
        let response = alert.runModal()
        if alert.suppressionButton?.state == .on { state.blocked = true }
        dialogStates[key] = state
        return response
    }

    func webView(_ webView: WKWebView, didCommit navigation: WKNavigation!) {
        dialogStates[ObjectIdentifier(webView)] = nil // a new document starts with a clean slate
        guard let wv = webView as? DogWebView else { return }
        wv.readerOpen = false
        wv.looksReadable = false
        stateChanged(wv)
    }

    func webView(_ webView: WKWebView, runJavaScriptAlertPanelWithMessage message: String, initiatedByFrame frame: WKFrameInfo,
                 completionHandler: @escaping () -> Void) {
        let alert = NSAlert()
        alert.informativeText = message
        alert.addButton(withTitle: "OK")
        _ = runPageDialog(alert, for: webView, frame: frame)
        completionHandler()
    }

    func webView(_ webView: WKWebView, runJavaScriptConfirmPanelWithMessage message: String, initiatedByFrame frame: WKFrameInfo,
                 completionHandler: @escaping (Bool) -> Void) {
        let alert = NSAlert()
        alert.informativeText = message
        alert.addButton(withTitle: "OK")
        alert.addButton(withTitle: "Cancelar")
        completionHandler(runPageDialog(alert, for: webView, frame: frame) == .alertFirstButtonReturn)
    }

    func webView(_ webView: WKWebView, runJavaScriptTextInputPanelWithPrompt prompt: String, defaultText: String?,
                 initiatedByFrame frame: WKFrameInfo, completionHandler: @escaping (String?) -> Void) {
        let alert = NSAlert()
        alert.informativeText = prompt
        let field = NSTextField(frame: NSRect(x: 0, y: 0, width: 280, height: 24))
        field.stringValue = defaultText ?? ""
        alert.accessoryView = field
        alert.addButton(withTitle: "OK")
        alert.addButton(withTitle: "Cancelar")
        completionHandler(runPageDialog(alert, for: webView, frame: frame) == .alertFirstButtonReturn ? field.stringValue : nil)
    }

    func webView(_ webView: WKWebView, runOpenPanelWith parameters: WKOpenPanelParameters, initiatedByFrame frame: WKFrameInfo,
                 completionHandler: @escaping ([URL]?) -> Void) {
        let panel = NSOpenPanel()
        panel.allowsMultipleSelection = parameters.allowsMultipleSelection
        panel.canChooseDirectories = parameters.allowsDirectories
        panel.canChooseFiles = true
        panel.begin { completionHandler($0 == .OK ? panel.urls : nil) }
    }

    // MARK: downloads (to ~/Downloads, like Safari)

    private func startDownload(_ download: WKDownload) {
        download.delegate = self
        downloads.insert(download)
    }

    func download(_ download: WKDownload, decideDestinationUsing response: URLResponse, suggestedFilename: String,
                  completionHandler: @escaping (URL?) -> Void) {
        let folder = FileManager.default.urls(for: .downloadsDirectory, in: .userDomainMask)[0]
        let name = (suggestedFilename as NSString).lastPathComponent
        var target = folder.appendingPathComponent(name.isEmpty ? "download" : name)
        let base = target.deletingPathExtension().lastPathComponent, ext = target.pathExtension
        var n = 1
        while FileManager.default.fileExists(atPath: target.path) {
            n += 1
            target = folder.appendingPathComponent(ext.isEmpty ? "\(base) (\(n))" : "\(base) (\(n)).\(ext)")
        }
        model.showToast("Baixando \(target.lastPathComponent)…")
        downloadTargets[ObjectIdentifier(download)] = target
        completionHandler(target)
    }

    func downloadDidFinish(_ download: WKDownload) {
        downloads.remove(download)
        if let file = downloadTargets.removeValue(forKey: ObjectIdentifier(download)) {
            Self.quarantine(file, from: download.originalRequest?.url)
        }
        model.showToast("Download concluído na pasta Downloads.")
    }

    /// Marks a download as coming from the internet, as Safari does, so Gatekeeper checks an app
    /// or installer before it first runs. Without it a downloaded .app would open unchecked.
    static func quarantine(_ file: URL, from origin: URL?) {
        var props: [String: Any] = [
            kLSQuarantineTypeKey as String: kLSQuarantineTypeWebDownload as String,
            kLSQuarantineAgentNameKey as String: "Dog Browser",
        ]
        if let origin { props[kLSQuarantineDataURLKey as String] = origin }
        var url = file
        var values = URLResourceValues()
        values.quarantineProperties = props
        try? url.setResourceValues(values)
    }

    func download(_ download: WKDownload, didFailWithError error: Error, resumeData: Data?) {
        downloads.remove(download)
        downloadTargets.removeValue(forKey: ObjectIdentifier(download))
        model.showToast("O download falhou: \(error.localizedDescription)")
    }
}

/// A temporary window for logins and payments (window.open with a size): it keeps window.opener,
/// so the site that opened it gets the result, and closes itself when the page calls window.close().
@MainActor
final class PopupWindowController: NSWindowController, NSWindowDelegate, WKUIDelegate {
    let webView: WKWebView
    weak var controller: PageController?

    init(configuration: WKWebViewConfiguration, features: WKWindowFeatures, controller: PageController) {
        webView = WKWebView(frame: .zero, configuration: configuration)
        self.controller = controller
        let w = CGFloat(features.width?.doubleValue ?? 520), h = CGFloat(features.height?.doubleValue ?? 640)
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: max(w, 320), height: max(h, 320)),
                              styleMask: [.titled, .closable, .resizable, .miniaturizable], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.title = "Janela temporária"
        window.contentView = webView
        window.center()
        super.init(window: window)
        window.delegate = self
        webView.uiDelegate = self
        webView.allowsMagnification = true
        // No address bar here, so the title always starts with the real site: a page can set
        // any title ("Google: fazer login"), but not the host it was loaded from.
        let update: (WKWebView) -> Void = { [weak window] wv in
            window?.title = PopupWindowController.titleFor(url: wv.url, title: wv.title)
        }
        observations = [
            webView.observe(\.title) { wv, _ in MainActor.assumeIsolated { update(wv) } },
            webView.observe(\.url) { wv, _ in MainActor.assumeIsolated { update(wv) } },
        ]
    }

    private var observations: [NSKeyValueObservation] = []

    static func titleFor(url: URL?, title: String?) -> String {
        guard let url, let host = url.host, !host.isEmpty else { return (title?.isEmpty == false ? title! : "Janela temporária") }
        let site = host.hasPrefix("www.") ? String(host.dropFirst(4)) : host
        let prefix = url.scheme == "https" ? "🔒 \(site)" : "⚠ Não seguro · \(site)"
        guard let title, !title.isEmpty else { return prefix }
        return "\(prefix) — \(title)"
    }

    required init?(coder: NSCoder) { fatalError() }

    func webViewDidClose(_ webView: WKWebView) { window?.close() }

    func windowWillClose(_ notification: Notification) {
        observations = []
        controller?.popupClosed(self)
    }

    func webView(_ webView: WKWebView, createWebViewWith configuration: WKWebViewConfiguration, for action: WKNavigationAction,
                 windowFeatures: WKWindowFeatures) -> WKWebView? {
        // A popup opening another window (rare: some payment flows) opens it in the same popup.
        if let url = action.request.url, UrlSafety.isWeb(url.absoluteString) { webView.load(URLRequest(url: url)) }
        return nil
    }
}

/// Lets through at most `count` link messages per page in any `per` seconds.
@MainActor
final class LinkLimiter {
    private let count: Int
    private let per: TimeInterval
    private var times: [Int64: [Date]] = [:]

    init(count: Int, per: TimeInterval) { self.count = count; self.per = per }

    func take(_ key: Int64) -> Bool {
        let now = Date()
        var recent = (times[key] ?? []).filter { now.timeIntervalSince($0) < per }
        guard recent.count < count else { times[key] = recent; return false }
        recent.append(now)
        times[key] = recent
        return true
    }
}
