import AppKit
import CoreServices
import DogCore
import WebKit

/// The downloads list: files go to ~/Downloads, like in Safari, and the list stays in the profile's dog.db.
@MainActor
final class DownloadController: NSObject, ObservableObject, WKDownloadDelegate {
    unowned let model: BrowserModel
    /// Newest first.
    @Published private(set) var items: [DownloadRecord]
    @Published var panelVisible = false

    /// Downloads WebKit is running, by the id of their line in the list.
    private var live: [Int64: WKDownload] = [:]
    /// WebKit does not keep a download alive: this does, until it has a line in the list.
    private var starting = Set<WKDownload>()
    private var resumeData: [Int64: Data] = [:]
    private var timer: Timer?

    /// Downloads are resumed and repeated through a web view; the page that started them may be closed by now.
    private lazy var helperView: WKWebView = {
        let config = WKWebViewConfiguration()
        config.websiteDataStore = model.websiteData
        return WKWebView(frame: .zero, configuration: config)
    }()

    init(model: BrowserModel) {
        self.model = model
        model.db.interruptUnfinishedDownloads()
        items = model.db.loadDownloads()
    }

    var activeCount: Int { items.filter(\.state.isActive).count }

    /// All running downloads together, for the toolbar button. Nil when nothing is downloading or no size is known.
    var overallFraction: Double? {
        let running = items.filter { $0.state == .inProgress && $0.totalBytes > 0 }
        guard !running.isEmpty else { return nil }
        return Double(running.reduce(0) { $0 + $1.receivedBytes }) / Double(running.reduce(0) { $0 + $1.totalBytes })
    }

    func start(_ download: WKDownload) {
        download.delegate = self
        starting.insert(download)
    }

    // MARK: actions

    func pause(_ id: Int64) {
        guard let download = live.removeValue(forKey: id) else { return }
        update(id) { $0.state = .paused }
        download.cancel { [weak self] data in
            MainActor.assumeIsolated {
                if let data {
                    self?.resumeData[id] = data
                } else {
                    self?.update(id) { $0.state = .interrupted; $0.error = "Este site não deixa continuar um download pausado." }
                }
            }
        }
    }

    func resume(_ id: Int64) {
        guard let data = resumeData.removeValue(forKey: id) else { return }
        update(id) { $0.state = .inProgress; $0.error = nil }
        helperView.resumeDownload(fromResumeData: data) { [weak self] download in
            MainActor.assumeIsolated {
                download.delegate = self
                self?.live[id] = download
                self?.watchProgress()
            }
        }
    }

    /// The private window closed: its unfinished downloads end with it.
    func cancelAll() {
        for item in items where item.state.isActive { cancel(item.id) }
    }

    func canResume(_ id: Int64) -> Bool { resumeData[id] != nil }

    func cancel(_ id: Int64) {
        guard let item = item(id), item.state.isActive else { return }
        resumeData[id] = nil
        update(id) { $0.state = .interrupted; $0.error = "Cancelado" }
        let removePart = { _ = try? FileManager.default.removeItem(atPath: item.path) }
        if let download = live.removeValue(forKey: id) {
            download.cancel { _ in removePart() }
        } else {
            removePart()
        }
    }

    /// Downloads the same address again, as a new line.
    func retry(_ id: Int64) {
        guard let item = item(id), UrlSafety.isWeb(item.url), let url = URL(string: item.url) else { return }
        remove(id)
        helperView.startDownload(using: URLRequest(url: url)) { [weak self] download in
            MainActor.assumeIsolated { self?.start(download) }
        }
    }

    /// Takes the line off the list. The file stays.
    func remove(_ id: Int64) {
        guard let item = item(id), !item.state.isActive else { return }
        resumeData[id] = nil
        model.db.deleteDownload(id)
        items.removeAll { $0.id == id }
    }

    func clearFinished() {
        model.db.clearFinishedDownloads()
        items.removeAll { !$0.state.isActive }
        resumeData = resumeData.filter { item($0.key) != nil }
    }

    func open(_ id: Int64) {
        guard let item = item(id), item.state == .completed else { return }
        if !NSWorkspace.shared.open(URL(fileURLWithPath: item.path)) { model.showToast("O arquivo não está mais na pasta.") }
    }

    func showInFinder(_ id: Int64) {
        guard let item = item(id) else { return }
        if FileManager.default.fileExists(atPath: item.path) {
            NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: item.path)])
        } else {
            NSWorkspace.shared.open(URL(fileURLWithPath: item.path).deletingLastPathComponent())
        }
    }

    // MARK: WebKit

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
        starting.remove(download)
        if let id = id(of: download) {
            update(id) { $0.path = target.path } // resumed from the start, in a new file
        } else {
            let url = response.url ?? download.originalRequest?.url
            let item = model.db.addDownload(url: url?.absoluteString ?? "", path: target.path, totalBytes: max(response.expectedContentLength, 0))
            items.insert(item, at: 0)
            live[item.id] = download
            panelVisible = true
        }
        watchProgress()
        completionHandler(target)
    }

    func downloadDidFinish(_ download: WKDownload) {
        guard let id = id(of: download), let item = item(id) else { return }
        live[id] = nil
        let file = URL(fileURLWithPath: item.path)
        // macOS keeps the address of every quarantined file: not from a private window.
        Self.quarantine(file, from: model.isPrivate ? nil : URL(string: item.url))
        let size = (try? file.resourceValues(forKeys: [.fileSizeKey]).fileSize).map(Int64.init) ?? item.receivedBytes
        update(id) {
            $0.state = .completed
            $0.receivedBytes = size
            $0.totalBytes = size
        }
        if !panelVisible { model.showToast("Download concluído: \(item.fileName)") }
    }

    func download(_ download: WKDownload, didFailWithError error: Error, resumeData data: Data?) {
        if starting.remove(download) != nil { model.showToast("O download falhou: \(error.localizedDescription)") }
        guard let id = id(of: download) else { return } // paused or cancelled here
        live[id] = nil
        resumeData[id] = data
        update(id) { $0.state = .interrupted; $0.error = "Falhou: \(error.localizedDescription)" }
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

    // MARK: list

    private func item(_ id: Int64) -> DownloadRecord? { items.first { $0.id == id } }
    private func id(of download: WKDownload) -> Int64? { live.first { $0.value === download }?.key }

    private func update(_ id: Int64, _ change: (inout DownloadRecord) -> Void) {
        guard let i = items.firstIndex(where: { $0.id == id }) else { return }
        var item = items[i]
        change(&item)
        guard item != items[i] else { return }
        items[i] = item
        model.db.updateDownload(item)
    }

    /// Reads the progress twice a second while something is downloading.
    private func watchProgress() {
        guard timer == nil else { return }
        timer = Timer.scheduledTimer(withTimeInterval: 0.5, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self else { return }
                for (id, download) in self.live {
                    let done = download.progress.completedUnitCount, total = download.progress.totalUnitCount
                    self.update(id) {
                        $0.receivedBytes = max(done, 0)
                        if total > 0 { $0.totalBytes = total }
                    }
                }
                if self.live.isEmpty {
                    self.timer?.invalidate()
                    self.timer = nil
                }
            }
        }
    }
}
