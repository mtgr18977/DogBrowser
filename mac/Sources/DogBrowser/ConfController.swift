import AppKit
import DogCore

/// Keeps the profile linked to a .conf file: reads it at start, when it changes in its folder and when
/// the app comes to the front; writes it a moment after a setting changes.
@MainActor
final class ConfController: ObservableObject {
    unowned let model: BrowserModel
    @Published private(set) var file: URL?
    private lazy var confLink = ConfLink(db: model.db, sites: model.sites)
    private var writeWork: DispatchWorkItem?
    private var readWork: DispatchWorkItem?
    private var watcher: DispatchSourceFileSystemObject?
    private var activation: NSObjectProtocol?

    init(model: BrowserModel) { self.model = model }

    private var profileName: String { model.profiles.current.name }

    func start() {
        file = confLink.file
        watch()
        readIfChanged()
        activation = NotificationCenter.default.addObserver(forName: NSApplication.didBecomeActiveNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.readIfChanged() }
        }
    }

    /// Loads the file if it exists, or creates it. Returns the lines it did not understand.
    func link(to file: URL) throws -> [String] {
        let warnings = try confLink.link(file, profileName: profileName)
        self.file = file
        watch()
        applied()
        return warnings
    }

    func unlink() {
        writeWork?.cancel()
        writeWork = nil
        confLink.unlink()
        file = nil
        watch()
    }

    func importFile(_ file: URL) throws -> [String] {
        let warnings = try confLink.apply(file)
        applied()
        if self.file != nil { scheduleWrite() }
        return warnings
    }

    func export(to file: URL) throws { try confLink.export(to: file, profileName: profileName) }

    func settingChanged(_ key: String) {
        if DogConfig.settingKeys.contains(key) { scheduleWrite() }
    }

    func scheduleWrite() {
        guard file != nil, !confLink.isApplying else { return }
        writeWork?.cancel()
        let work = DispatchWorkItem { [weak self] in MainActor.assumeIsolated { self?.flush() } }
        writeWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 1, execute: work)
    }

    /// Writes a change that is still waiting, also when the app quits.
    func flush() {
        guard let work = writeWork else { return }
        work.cancel()
        writeWork = nil
        do {
            try confLink.write(profileName: profileName)
        } catch {
            model.showToast("Não deu para gravar o .conf: \(error.localizedDescription)")
        }
    }

    private func readIfChanged() {
        guard file != nil, writeWork == nil else { return }
        do {
            guard let warnings = try confLink.loadIfChanged() else { return }
            applied()
            if let first = warnings.first { model.showToast("No .conf: \(first)") }
        } catch {
            model.showToast("Não deu para ler o .conf: \(error.localizedDescription)")
        }
    }

    private func applied() {
        model.pages.siteRulesChanged()
        model.settingsChangedOutside()
        model.sync.schedulePush()
    }

    /// Editors replace the file when saving, so the folder is what tells.
    private func watch() {
        watcher?.cancel()
        watcher = nil
        guard let folder = file?.resolvingSymlinksInPath().deletingLastPathComponent() else { return }
        let fd = open(folder.path, O_EVTONLY)
        guard fd >= 0 else { return }
        let source = DispatchSource.makeFileSystemObjectSource(fileDescriptor: fd, eventMask: [.write], queue: .main)
        source.setEventHandler { [weak self] in
            MainActor.assumeIsolated {
                guard let self else { return }
                self.readWork?.cancel()
                let work = DispatchWorkItem { [weak self] in MainActor.assumeIsolated { self?.readIfChanged() } }
                self.readWork = work
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.5, execute: work)
            }
        }
        source.setCancelHandler { close(fd) }
        source.resume()
        watcher = source
    }
}
