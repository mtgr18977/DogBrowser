import AppKit
import DogCore
import WebKit

/// Profiles: each one is a process with its own window, folder and WebKit data store, as on Windows and Linux.
@MainActor
final class ProfileController: ObservableObject {
    /// The folder of the default profile, which holds the list and the other profiles.
    let root: URL
    let registry: ProfileRegistry
    @Published private(set) var current: Profile
    @Published private(set) var all: [Profile] = []
    /// Held while this process runs: a profile is never open twice.
    private let lock: FileLock
    private var observers: [NSObjectProtocol] = []

    private static let openPage = Notification.Name("io.github.mtgr18977.dogbrowser.openPage")

    /// Opens the profile asked for in the launch options. Quits when it cannot, or when it is already open.
    init(root: URL, wanted: String?) {
        self.root = root
        registry = ProfileRegistry(root: root)
        var profile = registry.all[0]
        if let wanted {
            guard let found = registry.find(wanted) else { Self.quit("O Dog não tem um perfil chamado \(wanted).") }
            profile = found
        }
        // Without its own store it would share the default profile's sign-ins.
        if !profile.isDefault && profile.webData == nil { Self.quit("O perfil \(profile.name) está incompleto em profiles.json.") }
        if !profile.isDefault && !Self.supported { Self.quit(Self.needsSonoma) }
        let folder = registry.directory(of: profile)
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        lock = Self.lock(folder)
        if !lock.tryLock(), let owner = lock.owner, let app = NSRunningApplication(processIdentifier: owner) {
            app.activate(options: [.activateAllWindows, .activateIgnoringOtherApps])
            exit(0)
        }
        current = profile
        all = registry.all
    }

    var directory: URL { registry.directory(of: current) }

    /// Cookies and sign-ins of this profile.
    var websiteData: WKWebsiteDataStore {
        if #available(macOS 14, *), !current.isDefault, let id = current.webData { return WKWebsiteDataStore(forIdentifier: id) }
        return .default()
    }

    var windowTitle: String { current.isDefault ? "Dog Browser" : "\(current.displayName) · Dog Browser" }

    /// `--profile` and `--data-dir`, for another process of the app.
    func arguments(for profile: Profile) -> [String] {
        (LaunchOptions.usesDefaultDataDir ? [] : ["--data-dir", root.path]) + (profile.isDefault ? [] : ["--profile", profile.id])
    }

    func start(_ model: BrowserModel) {
        guard observers.isEmpty else { return }
        // Another window may have created, renamed or deleted a profile.
        observers.append(NotificationCenter.default.addObserver(forName: NSApplication.didBecomeActiveNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.reload() }
        })
        guard current.isDefault else { return }
        observers.append(DistributedNotificationCenter.default().addObserver(forName: Self.openPage, object: root.path, queue: .main) { [weak model] note in
            let address = note.userInfo?["url"] as? String
            MainActor.assumeIsolated {
                guard let address else { return }
                model?.navigate(typed: address)
                NSApp.activate(ignoringOtherApps: true)
            }
        })
    }

    private func reload() {
        let list = registry.all
        if list != all { all = list }
        if let me = list.first(where: { $0.id == current.id }), me != current { current = me }
    }

    // MARK: actions

    func open(_ profile: Profile, extra: [String] = []) {
        let configuration = NSWorkspace.OpenConfiguration()
        configuration.createsNewApplicationInstance = true
        configuration.arguments = arguments(for: profile) + extra
        NSWorkspace.shared.openApplication(at: Bundle.main.bundleURL, configuration: configuration) { _, error in
            guard let error else { return }
            Task { @MainActor in Self.warn("O perfil \(profile.name) não abriu", error.localizedDescription) }
        }
    }

    /// Links from other apps open in the default profile. macOS hands them to any process of the app that is running.
    func openFromAnotherApp(_ url: URL, in model: BrowserModel) {
        guard !current.isDefault else { return model.navigate(typed: url.absoluteString) }
        if Self.lock(root).tryLock() {
            open(registry.all[0], extra: ["--open", url.absoluteString])
        } else {
            DistributedNotificationCenter.default().postNotificationName(Self.openPage, object: root.path, userInfo: ["url": url.absoluteString], deliverImmediately: true)
        }
    }

    func create(name: String, emoji: String) throws -> Profile {
        let profile = try registry.create(name: name, emoji: emoji)
        reload()
        return profile
    }

    /// Deletes a closed profile: its folder, cookies and sign-ins.
    func delete(_ profile: Profile) async throws {
        let folder = registry.directory(of: profile)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let lock = Self.lock(folder)
        defer { withExtendedLifetime(lock) {} } // held until the folder is gone, so nobody opens it halfway
        guard lock.tryLock() else { throw UpdateError("Feche a janela do perfil \(profile.name) e tente de novo.") }
        if #available(macOS 14, *), let id = profile.webData {
            let stores = await withCheckedContinuation { done in
                WKWebsiteDataStore.fetchAllDataStoreIdentifiers { done.resume(returning: $0) }
            }
            if stores.contains(id) { try await WKWebsiteDataStore.remove(forIdentifier: id) }
        }
        try registry.delete(profile)
        reload()
    }

    // MARK: menu

    func askNew() {
        guard Self.supported else { return Self.warn("Perfis não funcionam neste macOS", Self.needsSonoma) }
        guard let answer = ask("Novo perfil", "Um perfil tem farejadas, histórico, configurações, logins e cookies próprios. Ele abre na sua janela.",
                               button: "Criar", name: "", emoji: "") else { return }
        attempt("Não deu para criar o perfil") { open(try create(name: answer.name, emoji: answer.emoji)) }
    }

    func askRename() {
        guard let answer = ask("Renomear perfil", "", button: "Salvar", name: current.name, emoji: current.emoji ?? "") else { return }
        attempt("Não deu para renomear o perfil") {
            try registry.rename(current.id, name: answer.name, emoji: answer.emoji)
            reload()
        }
    }

    func askDelete(_ profile: Profile, _ model: BrowserModel) {
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.messageText = "Apagar o perfil \(profile.displayName)?"
        alert.informativeText = "Apaga as farejadas, o histórico, os logins e os cookies desse perfil neste computador. Não dá para desfazer. Os arquivos baixados, a pasta de sincronização e o .conf ficam."
        alert.addButton(withTitle: "Cancelar")
        alert.addButton(withTitle: "Apagar").hasDestructiveAction = true
        guard alert.runModal() == .alertSecondButtonReturn else { return }
        Task {
            do {
                try await delete(profile)
                model.showToast("Perfil \(profile.name) apagado.")
            } catch {
                Self.warn("O perfil não foi apagado", error.localizedDescription)
            }
        }
    }

    private func ask(_ title: String, _ text: String, button: String, name: String, emoji: String) -> (name: String, emoji: String)? {
        let nameField = NSTextField(string: name)
        nameField.placeholderString = "Trabalho"
        let emojiField = NSTextField(string: emoji)
        emojiField.placeholderString = "Opcional"
        let grid = NSGridView(views: [[NSTextField(labelWithString: "Nome"), nameField], [NSTextField(labelWithString: "Emoji"), emojiField]])
        grid.rowAlignment = .firstBaseline
        nameField.widthAnchor.constraint(equalToConstant: 180).isActive = true
        emojiField.widthAnchor.constraint(equalToConstant: 180).isActive = true
        grid.frame.size = grid.fittingSize

        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = text
        alert.accessoryView = grid
        alert.addButton(withTitle: button)
        alert.addButton(withTitle: "Cancelar")
        alert.window.initialFirstResponder = nameField
        guard alert.runModal() == .alertFirstButtonReturn,
              !nameField.stringValue.trimmingCharacters(in: .whitespaces).isEmpty else { return nil }
        return (nameField.stringValue, emojiField.stringValue)
    }

    private func attempt(_ failure: String, _ action: () throws -> Void) {
        do { try action() } catch { Self.warn(failure, error.localizedDescription) }
    }

    // MARK: helpers

    /// WebKit keeps separate cookies per app only since macOS 14.
    private static var supported: Bool {
        if #available(macOS 14, *) { return true }
        return false
    }

    private static let needsSonoma = "Os perfis precisam do macOS 14 Sonoma ou mais novo, porque só nele o WebKit separa os logins de cada um."

    private static func lock(_ folder: URL) -> FileLock { FileLock(folder.appendingPathComponent("dog.lock")) }

    private static func warn(_ title: String, _ text: String) {
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = text
        alert.runModal()
    }

    private static func quit(_ reason: String) -> Never {
        warn("O Dog Browser não abriu o perfil", reason)
        exit(1)
    }
}
