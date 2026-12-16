import AppKit
import DogCore
import Foundation

/// Runs FolderSync for the window: pulls at start, when another computer's file changes and
/// every few minutes; pushes a few seconds after local changes. Same rhythm as on Windows.
@MainActor
final class SyncController: ObservableObject {
    unowned let model: BrowserModel
    @Published private(set) var folder: URL?
    @Published private(set) var lastError: String?
    @Published private(set) var lastSync: Date?
    @Published private(set) var otherDevices = 0
    private(set) var sync: FolderSync?
    private var pushWork: DispatchWorkItem?
    private var pullWork: DispatchWorkItem?
    private var periodic: Timer?
    private var watcher: DispatchSourceFileSystemObject?

    init(model: BrowserModel) { self.model = model }

    func start() {
        if let path = model.db.getSetting("sync.folder"), !path.isEmpty {
            enable(URL(fileURLWithPath: path))
        }
    }

    func enable(_ folder: URL) {
        disable()
        model.db.setSetting("sync.folder", folder.path)
        self.folder = folder
        let s = FolderSync(folder: folder, deviceId: model.deviceId, deviceName: Host.current().localizedName ?? "Mac",
                           trails: model.trails, sites: model.sites, db: model.db)
        s.settingChanged = { [weak self] _ in self?.model.settingsChangedOutside() }
        sync = s
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        watch(folder)
        pull()
        push()
        periodic = Timer.scheduledTimer(withTimeInterval: 300, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated {
                self?.pull()
                self?.push()
            }
        }
    }

    func disable() {
        periodic?.invalidate()
        periodic = nil
        pushWork?.cancel()
        pullWork?.cancel()
        watcher?.cancel()
        watcher = nil
        sync = nil
        folder = nil
        model.db.setSetting("sync.folder", "")
    }

    /// The folder's own change events (a file added or replaced) trigger a pull two seconds later.
    private func watch(_ folder: URL) {
        let fd = open(folder.path, O_EVTONLY)
        guard fd >= 0 else { return }
        let source = DispatchSource.makeFileSystemObjectSource(fileDescriptor: fd, eventMask: [.write, .rename, .extend], queue: .main)
        source.setEventHandler { [weak self] in
            MainActor.assumeIsolated { self?.schedulePull() }
        }
        source.setCancelHandler { close(fd) }
        source.resume()
        watcher = source
    }

    private func schedulePull() {
        pullWork?.cancel()
        let work = DispatchWorkItem { [weak self] in MainActor.assumeIsolated { self?.pull() } }
        pullWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 2, execute: work)
    }

    func schedulePush() {
        guard sync != nil else { return }
        pushWork?.cancel()
        let work = DispatchWorkItem { [weak self] in MainActor.assumeIsolated { self?.push() } }
        pushWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 3, execute: work)
    }

    func pull() {
        guard let sync else { return }
        let result = sync.pull()
        otherDevices = result.devices
        lastSync = Date()
        lastError = nil
        if result.changedAnything {
            model.pages.siteRulesChanged()
            schedulePush() // pass the merged tree on, so a third computer gets it
        }
    }

    func push() {
        guard let sync else { return }
        do {
            try sync.push()
            lastSync = Date()
            lastError = nil
        } catch {
            lastError = error.localizedDescription
        }
    }
}
