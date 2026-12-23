import AppKit
import Combine
import DogCore
import SwiftUI
import WebKit

/// One visible row of the sidebar tree: a snapshot, so SwiftUI notices every change.
struct TreeRow: Identifiable, Equatable {
    let id: Int64
    let kind: NodeKind
    let title: String
    let url: String?
    let faviconUrl: String?
    let depth: Int
    let hasChildren: Bool
    let isExpanded: Bool
}

/// The app's state and every user action. Everything runs on the main thread, like on Windows.
@MainActor
final class BrowserModel: ObservableObject {
    let profiles: ProfileController
    let dataDir: URL
    /// The window this private one was opened from; nil in the normal window.
    private let source: BrowserModel?
    var isPrivate: Bool { source != nil }
    let db: SqliteStore
    let trails: TrailStore
    let sites: SiteRuleSet
    let router: NavigationRouter
    let deviceId: String
    lazy var pages = PageController(model: self)
    lazy var adblock: Adblocker = Adblocker(model: self, following: source?.adblock)
    /// Cookies, logins and cache. A private window has its own, only in memory.
    lazy var websiteData: WKWebsiteDataStore = isPrivate ? .nonPersistent() : profiles.websiteData
    lazy var sync = SyncController(model: self)
    lazy var conf = ConfController(model: self)
    lazy var downloads = DownloadController(model: self)
    lazy var updates = UpdateController(model: self)

    @Published private(set) var rows: [TreeRow] = []
    @Published var currentId: Int64?
    @Published var expanded: Set<Int64> = []
    @Published var appearance: AppearanceSettings
    @Published var searchText = ""
    @Published var commandBoxVisible = false
    @Published var commandText = ""
    @Published var renamingId: Int64?
    @Published var historyVisible = false
    @Published var importBookmarksVisible = false
    /// The item whose emoji is being chosen.
    @Published var emojiId: Int64?

    // Procurar na página.
    @Published var findVisible = false
    @Published var findText = ""
    @Published var findFailed = false
    @Published var findFocusRequest = 0
    @Published var toast: String?
    @Published var sidebarVisibility: NavigationSplitViewVisibility = .all

    // The current page, for the toolbar.
    @Published var pageUrl = ""
    @Published var pageTitle = ""
    @Published var canGoBack = false
    @Published var canGoForward = false
    @Published var isLoading = false
    @Published var progress: Double = 0
    @Published var readerOpen = false
    @Published var looksReadable = false
    @Published var blockedCount = 0

    private var saveStateWork: DispatchWorkItem?
    private var toastWork: DispatchWorkItem?

    convenience init(profiles: ProfileController) throws {
        self.init(profiles: profiles, db: try SqliteStore(path: profiles.directory.appendingPathComponent("dog.db").path), source: nil)
    }

    /// A private window: the settings of `source`, and everything else empty and only in memory.
    convenience init(privateFrom source: BrowserModel) {
        self.init(profiles: source.profiles, db: .privateCopy(of: source.db), source: source)
    }

    private init(profiles: ProfileController, db: SqliteStore, source: BrowserModel?) {
        self.profiles = profiles
        dataDir = profiles.directory
        self.db = db
        self.source = source
        trails = TrailStore(repo: db)
        sites = SiteRuleSet(userRules: db.loadSiteRules())
        router = NavigationRouter(store: trails, rules: sites)
        if let id = db.getSetting("sync.deviceId"), !id.isEmpty {
            deviceId = id
        } else {
            deviceId = String(UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased().prefix(12))
            db.setSetting("sync.deviceId", deviceId)
        }
        appearance = AppearanceSettings.load(db.getSetting)

        // Closed pages older than 30 days are deleted for good, like on Windows.
        trails.purgeClosed(before: Stamp.now().adding(seconds: -30 * 86_400))
        db.purgeTombstones(before: Stamp.now().adding(seconds: -90 * 86_400))
        db.purgeHistory(before: Stamp.now().adding(seconds: -90 * 86_400))

        let state = db.loadWindowState(1)
        expanded = state.expandedNodeIds
        trails.ensureTrailhead()
        if let cur = state.currentNodeId, trails.get(cur)?.isOpen == true {
            currentId = cur
        } else {
            currentId = trails.ensureTrailhead().id
        }

        sites.onChange = { [weak self] rule in
            self?.db.saveSiteRule(rule)
            self?.conf.scheduleWrite()
        }
        db.settingWritten = { [weak self] key in self?.conf.settingChanged(key) }
        trails.onChange { [weak self] change in self?.treeChanged(change) }
        trails.onReload { [weak self] in self?.treeReloaded() }
        rebuildRows()
    }

    /// Where profiles live: ~/Library/Application Support/DogBrowser.
    nonisolated static var defaultDataDir: URL {
        FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("DogBrowser")
    }

    private var started = false

    func start() {
        guard !started else { return }
        started = true
        if !isPrivate {
            profiles.start(self)
            conf.start()
        }
        applyAppearance()
        adblock.start()
        sync.start()
        if !LaunchOptions.isCI && !isPrivate { updates.checkIfDue() }
        if let cur = currentId { select(cur) }
    }

    /// The private window closed: its pages stop, and what they stored goes away.
    func endPrivateWindow() {
        guard isPrivate else { return }
        downloads.cancelAll()
        pages.closeAll()
        websiteData.removeData(ofTypes: WKWebsiteDataStore.allWebsiteDataTypes(), modifiedSince: .distantPast) {}
    }

    // MARK: tree

    func rebuildRows() {
        var out: [TreeRow] = []
        func walk(_ parent: Int64?, _ depth: Int) {
            for n in trails.children(of: parent) {
                let kids = !trails.children(of: n.id).isEmpty
                let open = expanded.contains(n.id)
                out.append(TreeRow(id: n.id, kind: n.kind, title: n.displayTitle, url: n.url, faviconUrl: n.faviconUrl,
                                   depth: depth, hasChildren: kids, isExpanded: open))
                if kids && open { walk(n.id, depth + 1) }
            }
        }
        walk(nil, 0)
        if out != rows { rows = out }
    }

    var searchResults: [TrailSearchResult] { TrailSearch.search(trails, searchText, max: 60) }

    private var importing = false

    private func treeChanged(_ change: TrailChange) {
        if importing { return } // hundreds of new items: one update at the end
        if change.kind == .added, let p = change.node.parentId { expanded.insert(p) }
        rebuildRows()
        if change.node.id == currentId { refreshPageInfo() }
        sync.schedulePush()
    }

    private func treeReloaded() {
        for (id, _) in pages.liveViews where trails.get(id)?.isOpen != true { pages.drop(id) }
        if let cur = currentId, trails.get(cur)?.isOpen != true {
            currentId = trails.ensureTrailhead().id
        }
        rebuildRows()
    }

    func toggleExpanded(_ id: Int64) {
        if expanded.contains(id) { expanded.remove(id) } else { expanded.insert(id) }
        rebuildRows()
        scheduleSaveState()
    }

    /// Shows a node: a page gets its web view (created and loaded if needed).
    func select(_ id: Int64) {
        guard let node = trails.get(id), node.isOpen else { return }
        if id != currentId { closeFind() }
        currentId = id
        // Make sure the row is visible.
        for a in trails.ancestors(of: id) where !expanded.contains(a.id) { expanded.insert(a.id) }
        rebuildRows()
        if node.kind == .page {
            pages.show(node)
            trails.markVisited(id)
        }
        refreshPageInfo()
        scheduleSaveState()
    }

    var currentNode: TrailNode? { currentId.flatMap(trails.get) }

    var currentTrailheadId: Int64? { currentId.flatMap { trails.trailhead(of: $0)?.id } }

    func refreshPageInfo() {
        let wv = currentId.flatMap { pages.liveViews[$0] }
        pageUrl = wv?.url?.absoluteString ?? currentNode?.url ?? ""
        pageTitle = currentNode?.displayTitle ?? ""
        canGoBack = wv?.canGoBack ?? false
        canGoForward = wv?.canGoForward ?? false
        isLoading = wv?.isLoading ?? false
        progress = wv?.estimatedProgress ?? 0
        readerOpen = wv?.readerOpen ?? false
        looksReadable = wv?.looksReadable ?? false
        blockedCount = wv?.blockedCount ?? 0
    }

    private func scheduleSaveState() {
        saveStateWork?.cancel()
        let work = DispatchWorkItem { [weak self] in self?.saveState() }
        saveStateWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.5, execute: work)
    }

    func saveState() {
        db.saveWindowState(WindowState(windowId: 1, expandedNodeIds: expanded.filter { trails.get($0) != nil }, currentNodeId: currentId))
    }

    // MARK: actions

    func openCommandBox(prefill: String = "") {
        commandText = prefill
        commandBoxVisible = true
    }

    /// The address box: a URL or a search becomes a new page at the end of the current farejada.
    func navigate(typed text: String) {
        commandBoxVisible = false
        let url = CommandParser.toUrl(text, searchTemplate: searchTemplate)
        if let node = router.route(NavigationRequest(targetUrl: url, sourceNodeId: nil, origin: .typed, currentTrailheadId: currentTrailheadId)) {
            select(node.id)
        }
    }

    var searchTemplate: String {
        get { db.getSetting("search.template") ?? CommandParser.defaultSearchTemplate }
        set { db.setSetting("search.template", newValue); objectWillChange.send() }
    }

    /// YouTube in H.264 (on unless turned off): see PageScript.youtubeH264.
    var youtubeH264: Bool {
        get { db.getSetting("video.youtubeH264") != "false" }
        set {
            db.setSetting("video.youtubeH264", newValue ? "true" : "false")
            objectWillChange.send()
            pages.siteRulesChanged() // new scripts; open YouTube pages pick them up on reload
            if let host = UrlNormalizer.hostOf(pageUrl), host.hasSuffix("youtube.com") || host.hasSuffix("youtube-nocookie.com") { reload() }
        }
    }

    func newTrailhead() {
        let head = trails.createTrailhead(title: "Nova farejada")
        select(head.id)
        renamingId = head.id
    }

    func newFolder() {
        let f = trails.createFolder(title: "Nova pasta")
        renamingId = f.id
    }

    func close(_ id: Int64) {
        guard trails.get(id) != nil else { return }
        let next = id == currentId || trails.ancestors(of: currentId ?? -1).contains(where: { $0.id == id })
            ? trails.suggestFocusAfterClose(id) : nil
        let closed = trails.close(id)
        for n in closed { pages.drop(n.id) }
        if let next { select(next.id) } else if currentId.flatMap(trails.get)?.isOpen != true { select(trails.ensureTrailhead().id) }
        showToast(closed.count > 1 ? "\(closed.count) páginas fechadas. ⇧⌘T reabre." : "Página fechada. ⇧⌘T reabre.")
    }

    func closeCurrent() { if let id = currentId { close(id) } }

    func reopenLastClosed() {
        if let node = trails.reopenLastClosed() { select(node.id) }
    }

    func rename(_ id: Int64, to title: String) {
        renamingId = nil
        let t = title.trimmingCharacters(in: .whitespacesAndNewlines)
        if !t.isEmpty { trails.rename(id, t) }
    }

    func moveUpDown(_ id: Int64, by delta: Int) {
        guard let node = trails.get(id) else { return }
        let siblings = trails.children(of: node.parentId)
        guard let i = siblings.firstIndex(where: { $0.id == id }) else { return }
        let target = i + delta
        guard target >= 0, target < siblings.count else { return }
        try? trails.move(id, to: node.parentId, index: target)
    }

    /// An item dragged in the sidebar was dropped on another one.
    func drop(_ id: Int64, on target: Int64, _ place: TrailStore.DropPlace) {
        do {
            try trails.drop(id, on: target, place, isExpanded: expanded.contains(target))
            if place == .into, !expanded.contains(target) { toggleExpanded(target) }
        } catch {
            showToast("Não dá para mover um item para dentro dele mesmo.")
        }
    }

    func setEmoji(_ id: Int64, _ emoji: String) { trails.setEmoji(id, emoji) }

    func copyMarkdown(_ id: Int64) {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(MarkdownTrails.export(trails, id), forType: .string)
        showToast("Copiado como Markdown.")
    }

    func importMarkdown() {
        let text = NSPasteboard.general.string(forType: .string) ?? ""
        let found = importFarejada {
            let head = trails.createTrailhead(title: "Importada")
            if !MarkdownTrails.importList(trails, into: head.id, text).isEmpty { return head }
            trails.delete(head.id)
            return nil
        }
        showToast(found ? "Lista importada numa farejada nova."
                        : "Não há uma lista em Markdown na área de transferência. Copie a lista e tente de novo.")
    }

    /// False when the file has no links.
    func importBookmarks(from file: URL, title: String) throws -> Bool {
        let bookmarks = try BookmarkImport.parse(Data(contentsOf: file))
        return importFarejada { BookmarkImport.importInto(trails, bookmarks, title: title) }
    }

    /// Adds many items at once, then shows the new farejada open, with its folders closed.
    private func importFarejada(_ add: () -> TrailNode?) -> Bool {
        importing = true
        let head = add()
        importing = false
        guard let head else { return false }
        expanded.insert(head.id)
        select(head.id)
        sync.schedulePush()
        return true
    }

    func nextPage(backwards: Bool) {
        if let n = trails.nextOpenPage(after: currentId, backwards: backwards) { select(n.id) }
    }

    func parentPage() {
        if let id = currentId, let p = trails.parentPage(of: id) { select(p.id) }
    }

    func goBack() { currentId.flatMap { pages.liveViews[$0] }?.goBack() }
    func goForward() { currentId.flatMap { pages.liveViews[$0] }?.goForward() }
    func reload() {
        guard let id = currentId else { return }
        if let wv = pages.liveViews[id] { wv.reload() } else if let n = trails.get(id), n.kind == .page { pages.show(n) }
    }
    func stopLoading() { currentId.flatMap { pages.liveViews[$0] }?.stopLoading() }

    func zoom(_ factor: Double?) {
        guard let wv = currentId.flatMap({ pages.liveViews[$0] }) else { return }
        wv.pageZoom = factor.map { min(max(wv.pageZoom * $0, 0.3), 3) } ?? 1
    }

    // MARK: find in page and reading mode

    private var currentView: DogWebView? { currentId.flatMap { pages.liveViews[$0] } }

    func openFind() {
        guard currentView != nil else { return }
        findVisible = true
        findFocusRequest += 1
    }

    func closeFind() {
        guard findVisible else { return }
        findVisible = false
        findFailed = false
        if let wv = currentView { wv.window?.makeFirstResponder(wv) }
    }

    /// While typing, the search starts again from the current match instead of jumping to the next one.
    func findTyped() {
        currentView?.evaluateJavaScript("if (getSelection().rangeCount) getSelection().collapseToStart(); true", in: nil, in: .defaultClient) { [weak self] _ in
            MainActor.assumeIsolated { self?.findNext() }
        }
    }

    func findNext(backwards: Bool = false) {
        guard let wv = currentView else { return }
        guard !findText.isEmpty else { findFailed = false; return }
        let options = WKFindConfiguration()
        options.backwards = backwards
        wv.find(findText, configuration: options) { [weak self] result in
            MainActor.assumeIsolated { self?.findFailed = !result.matchFound }
        }
    }

    func toggleReader() {
        guard let wv = currentView, UrlSafety.isWeb(pageUrl) else { return }
        pages.toggleReader(wv)
    }

    var appIsDark: Bool { appearance.isDark(systemIsDark: systemIsDark) }

    // MARK: per-site rules (toolbar menu)

    var currentSiteRule: SiteRule { sites.rule(for: pageUrl) }

    func updateCurrentSite(_ change: (inout SiteRule) -> Void) {
        guard let host = UrlNormalizer.hostOf(pageUrl) else { return }
        var rule = sites.rule(for: host)
        if rule.domain != host && rule.updatedAt.isZero { rule = SiteRule(domain: host, linksInPlace: rule.linksInPlace, adblockPaused: rule.adblockPaused, popupPolicy: rule.popupPolicy) }
        change(&rule)
        sites.set(rule)
        objectWillChange.send()
        pages.siteRulesChanged()
        sync.schedulePush()
        reload()
    }

    // MARK: appearance

    func setAppearance(_ a: AppearanceSettings) {
        appearance = a
        a.save { db.setSetting($0, $1) }
        applyAppearance()
        sync.schedulePush()
    }

    func applyAppearance() {
        if !isPrivate { // the whole app has one light/dark setting, and the normal window owns it
            switch appearance.theme {
            case .system: NSApp.appearance = nil
            case .light: NSApp.appearance = NSAppearance(named: .aqua)
            case .dark: NSApp.appearance = NSAppearance(named: .darkAqua)
            }
        }
        pages.applyAppearance()
    }

    /// A synced or imported setting changed outside the settings window.
    func settingsChangedOutside() {
        let a = AppearanceSettings.load(db.getSetting)
        if a != appearance {
            appearance = a
            applyAppearance()
        }
        adblock.enabledChanged()
        pages.refreshReaders()
        objectWillChange.send()
    }

    var systemIsDark: Bool { NSApp.effectiveAppearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua }

    // MARK: feedback

    func showToast(_ text: String) {
        toast = text
        toastWork?.cancel()
        let work = DispatchWorkItem { [weak self] in self?.toast = nil }
        toastWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 3, execute: work)
    }
}
