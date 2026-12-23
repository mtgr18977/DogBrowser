import Combine
import DogCore
import Foundation
import WebKit

/// The Mac ad blocker: EasyList and EasyPrivacy, converted to WebKit content-blocker rules and
/// compiled once by WebKit (WKContentRuleListStore keeps the compiled list between launches).
/// Lists are refreshed every 4 days, like on Windows. Pausing on a site removes the list from
/// that page's web view. YouTube's video ads need scripts too: see YouTubeAds.
@MainActor
final class Adblocker: ObservableObject {
    nonisolated static let identifier = "dog-adblock"
    static let refreshInterval: TimeInterval = 4 * 86_400
    static let lists: [(id: String, url: String, fallback: String)] = [
        ("easylist", "https://easylist.to/easylist/easylist.txt", "https://raw.githubusercontent.com/easylist/easylist/gh-pages/easylist.txt"),
        ("easyprivacy", "https://easylist.to/easylist/easyprivacy.txt", "https://raw.githubusercontent.com/easylist/easylist/gh-pages/easyprivacy.txt"),
    ]

    /// uBlock Origin's lists, for YouTube. Their scripts chase YouTube's changes, so they are refreshed every day.
    static let youTubeLists: [(id: String, url: String, fallback: String)] = [
        ("ublock-filters", "https://ublockorigin.github.io/uAssets/filters/filters.txt", "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/filters.txt"),
        ("ublock-quick-fixes", "https://ublockorigin.github.io/uAssets/filters/quick-fixes.txt", "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/quick-fixes.txt"),
    ]

    unowned let model: BrowserModel
    @Published private(set) var ruleList: WKContentRuleList?
    @Published private(set) var status = "Carregando…"
    @Published private(set) var busy = false
    /// The script that takes the ads out of YouTube videos, once it is ready.
    private var youTubeScript: String?
    @Published private(set) var youTubeStatus = ""

    /// A private window uses the rules the normal window compiled, instead of its own.
    private let followed: Adblocker?
    private var following: AnyCancellable?

    init(model: BrowserModel, following followed: Adblocker? = nil) {
        self.model = model
        self.followed = followed
    }

    var enabled: Bool {
        get { model.db.getSetting("adblock.enabled") != "false" }
        set {
            model.db.setSetting("adblock.enabled", newValue ? "true" : "false")
            enabledChanged()
            model.sync.schedulePush()
        }
    }

    func enabledChanged() {
        objectWillChange.send()
        model.pages.adblockChanged()
        refreshYouTubeIfOld()
    }

    private var cacheDir: URL { model.dataDir.appendingPathComponent("listas") }

    private var store: WKContentRuleListStore {
        WKContentRuleListStore(url: model.dataDir.appendingPathComponent("regras-compiladas")) ?? .default()
    }

    /// For new pages; nil when the blocker is off, or paused on YouTube.
    var youTubeScriptInUse: String? {
        enabled && !model.sites.rule(for: "www.youtube.com").adblockPaused ? (followed ?? self).youTubeScript : nil
    }

    func start() {
        if let followed {
            following = followed.$ruleList.sink { [weak self] list in
                MainActor.assumeIsolated {
                    self?.ruleList = list
                    self?.model.pages.adblockChanged()
                }
            }
            return
        }
        youTubeScript = try? String(contentsOf: youTubeFile, encoding: .utf8)
        if youTubeScript != nil { youTubeStatus = Self.youTubeReady }
        refreshYouTubeIfOld()
        store.lookUpContentRuleList(forIdentifier: Self.identifier) { [weak self] list, _ in
            MainActor.assumeIsolated {
                guard let self else { return }
                if let list {
                    self.ruleList = list
                    self.status = self.model.db.getSetting("adblock.mac.summary") ?? "Pronto."
                    self.model.pages.adblockChanged()
                }
                let last = self.model.db.getSetting("adblock.mac.updated").flatMap(Stamp.parse)?.date ?? .distantPast
                if list == nil || Date().timeIntervalSince(last) > Self.refreshInterval {
                    Task { await self.refresh() }
                }
            }
        }
    }

    // MARK: YouTube

    private static let youTubeReady = "Tira os anúncios dos vídeos."
    private var youTubeFile: URL { cacheDir.appendingPathComponent("youtube.js") }
    private var youTubeBusy = false

    /// The script was made by this version of the app: another one may bring other scriptlets.
    private var youTubeMadeBy: String { UpdateController.currentVersion?.description ?? "" }

    private func refreshYouTubeIfOld() {
        let last = model.db.getSetting("adblock.youtube.updated").flatMap(Stamp.parse)?.date ?? .distantPast
        let current = youTubeScript != nil && model.db.getSetting("adblock.youtube.madeBy") == youTubeMadeBy
        guard followed == nil, enabled, !current || Date().timeIntervalSince(last) > 86_400 else { return }
        Task { await refreshYouTube() }
    }

    private func refreshYouTube() async {
        guard !youTubeBusy else { return }
        youTubeBusy = true
        defer { youTubeBusy = false }
        guard let library = Bundle.main.privateFrameworksURL?.appendingPathComponent("libdogblock.dylib"),
              let scriptlets = Bundle.main.url(forResource: "scriptlets", withExtension: "json", subdirectory: "Adblock"),
              FileManager.default.fileExists(atPath: library.path) else {
            youTubeStatus = "Esta cópia do Dog veio sem os scripts do YouTube."
            return
        }
        let lists = await fetch(Self.youTubeLists)
        guard lists.count == Self.youTubeLists.count else { return } // offline: keep the script of the last time
        do {
            let script = try await Task.detached(priority: .utility) {
                try YouTubeAds.script(library: library, scriptlets: String(contentsOf: scriptlets, encoding: .utf8), lists: lists)
            }.value
            guard let script else { return }
            try script.write(to: youTubeFile, atomically: true, encoding: .utf8)
            youTubeScript = script
            youTubeStatus = Self.youTubeReady
            model.db.setSetting("adblock.youtube.madeBy", youTubeMadeBy)
            model.db.setSetting("adblock.youtube.updated", Stamp.now().iso)
            model.pages.adblockChanged()
        } catch {
            youTubeStatus = "Não deu para preparar os scripts: \(error.localizedDescription)"
        }
    }

    // MARK: lists

    /// The lists from the network, or their last copy. One that has neither is left out.
    private func fetch(_ lists: [(id: String, url: String, fallback: String)]) async -> [String] {
        try? FileManager.default.createDirectory(at: cacheDir, withIntermediateDirectories: true)
        var texts: [String] = []
        for list in lists {
            let file = cacheDir.appendingPathComponent(list.id + ".txt")
            var downloaded = await Self.download(list.url)
            if downloaded == nil { downloaded = await Self.download(list.fallback) }
            if let text = downloaded {
                try? text.write(to: file, atomically: true, encoding: .utf8)
                texts.append(text)
            } else if let cached = try? String(contentsOf: file, encoding: .utf8) {
                texts.append(cached)
            }
        }
        return texts
    }

    /// Atualizar listas agora.
    func refreshAll() async {
        await refresh()
        await refreshYouTube()
    }

    /// Downloads the lists (keeping the cached copy when offline), converts and compiles them.
    func refresh() async {
        guard !busy else { return }
        busy = true
        defer { busy = false }
        status = "Baixando listas…"
        let texts = await fetch(Self.lists)
        guard !texts.isEmpty else {
            status = ruleList == nil ? "Sem internet para baixar as listas." : "Listas não atualizadas (sem internet)."
            return
        }
        status = "Preparando regras…"
        let input = texts
        let result = await Task.detached(priority: .utility) { ContentBlockerConverter.convert(lists: input) }.value
        let store = self.store
        let json = result.json
        do {
            let list: WKContentRuleList? = try await withCheckedThrowingContinuation { cont in
                store.compileContentRuleList(forIdentifier: Self.identifier, encodedContentRuleList: json) { list, error in
                    if let error { cont.resume(throwing: error) } else { cont.resume(returning: list) }
                }
            }
            ruleList = list
            let fmt = NumberFormatter()
            fmt.numberStyle = .decimal
            fmt.locale = Locale(identifier: "pt_BR")
            let summary = "\(fmt.string(from: NSNumber(value: result.ruleCount)) ?? "\(result.ruleCount)") regras (EasyList + EasyPrivacy)."
            status = summary
            model.db.setSetting("adblock.mac.summary", summary)
            model.db.setSetting("adblock.mac.updated", Stamp.now().iso)
            model.pages.adblockChanged()
        } catch {
            status = "O WebKit recusou as regras: \(error.localizedDescription)"
        }
    }

    private static func download(_ url: String) async -> String? {
        guard let u = URL(string: url) else { return nil }
        var req = URLRequest(url: u)
        req.timeoutInterval = 30
        guard let (data, response) = try? await URLSession.shared.data(for: req),
              (response as? HTTPURLResponse)?.statusCode == 200, data.count > 1000 else { return nil }
        return String(decoding: data, as: UTF8.self)
    }

    /// Attaches the list to a page's content controller, unless the blocker is off or paused on that site.
    func apply(to ucc: WKUserContentController, url: String?) {
        ucc.removeAllContentRuleLists()
        guard enabled, let list = ruleList else { return }
        if let url, model.sites.rule(for: url).adblockPaused { return }
        ucc.add(list)
    }
}
