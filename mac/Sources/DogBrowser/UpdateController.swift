import AppKit
import CryptoKit
import DogCore

/// Looks for a newer release once a day and installs it when asked: downloads the .dmg, checks it
/// against the SHA-256 GitHub publishes, swaps the app and opens it again.
@MainActor
final class UpdateController: ObservableObject {
    unowned let model: BrowserModel
    @Published private(set) var available: UpdateInfo?
    /// Set while the update is downloaded (0 to 1) and installed (1).
    @Published private(set) var progress: Double?

    init(model: BrowserModel) { self.model = model }

    /// Nil when run from the checkout (`swift run`), where there is no app to update.
    static let currentVersion = (Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String).flatMap { AppVersion($0) }

    var auto: Bool {
        get { model.db.getSetting("update.auto") != "false" }
        set { model.db.setSetting("update.auto", newValue ? "true" : "false"); objectWillChange.send() }
    }

    /// The daily check. Quiet when it fails (offline, for one).
    func checkIfDue() {
        guard auto, UpdateInfo.isDue(lastCheck: model.db.getSetting("update.lastCheck")) else { return }
        Task { _ = try? await check() }
    }

    /// Procurar atualizações, from the menu.
    func checkNow() {
        Task {
            do {
                if try await check() == nil { model.showToast("O Dog Browser está na versão mais nova.") }
            } catch {
                model.showToast("Não deu para procurar atualizações: \(error.localizedDescription)")
            }
        }
    }

    func dismiss() { available = nil }

    private func check() async throws -> UpdateInfo? {
        guard let current = Self.currentVersion else { return nil }
        var request = URLRequest(url: UpdateInfo.latestRelease)
        request.setValue("DogBrowser/\(current)", forHTTPHeaderField: "User-Agent")
        request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        let (data, response) = try await URLSession.shared.data(for: request)
        guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw UpdateError("o GitHub não respondeu") }
        model.db.setSetting("update.lastCheck", Stamp.now().iso)
        available = UpdateInfo.parse(data, current: current)
        return available
    }

    /// Atualizar: when the app cannot replace itself, opens the release page instead.
    func install() {
        guard let update = available, progress == nil else { return }
        guard AppInstaller.canReplace(Bundle.main.bundleURL) else {
            if let page = update.page { model.navigate(typed: page.absoluteString) }
            model.showToast("O Dog não pode trocar o app nesta pasta. Baixe o .dmg e arraste para Aplicativos.")
            return
        }
        guard model.downloads.activeCount == 0 else {
            model.showToast("Espere os downloads terminarem para atualizar.")
            return
        }
        let id = Bundle.main.bundleIdentifier ?? ""
        guard NSRunningApplication.runningApplications(withBundleIdentifier: id).count <= 1 else {
            model.showToast("Feche as janelas dos outros perfis para atualizar.")
            return
        }
        progress = 0
        Task {
            do {
                let dmg = try await download(update)
                defer { try? FileManager.default.removeItem(at: dmg) }
                try await AppInstaller.install(dmg, version: update.version, over: Bundle.main.bundleURL)
                AppInstaller.reopenAfterQuit(Bundle.main.bundleURL, arguments: model.profiles.arguments(for: model.profiles.current))
                NSApp.terminate(nil)
            } catch {
                let alert = NSAlert()
                alert.messageText = "A atualização não foi instalada"
                alert.informativeText = "\(error.localizedDescription)\n\nO Dog continua na versão atual."
                alert.addButton(withTitle: "OK")
                if update.page != nil { alert.addButton(withTitle: "Abrir a página da versão") }
                if alert.runModal() == .alertSecondButtonReturn, let page = update.page { model.navigate(typed: page.absoluteString) }
            }
            progress = nil
        }
    }

    private func download(_ update: UpdateInfo) async throws -> URL {
        // The new app runs with the user's rights: never install a file that is not the one GitHub published.
        guard let expected = update.sha256 else { throw UpdateError("O GitHub não publicou o SHA-256 desta versão.") }
        let watcher = DownloadWatcher { [weak self] fraction in Task { @MainActor in self?.progress = min(fraction, 0.99) } }
        let (temp, response) = try await URLSession.shared.download(for: URLRequest(url: update.dmgUrl), delegate: watcher)
        guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw UpdateError("O GitHub não entregou o arquivo.") }
        let dmg = FileManager.default.temporaryDirectory.appendingPathComponent("DogBrowser-\(UUID().uuidString).dmg")
        try FileManager.default.moveItem(at: temp, to: dmg)
        guard try await AppInstaller.sha256(of: dmg) == expected else {
            try? FileManager.default.removeItem(at: dmg)
            throw UpdateError("O arquivo baixado não confere com o publicado no GitHub (SHA-256).")
        }
        progress = 1
        return dmg
    }
}

struct UpdateError: LocalizedError {
    let errorDescription: String?
    init(_ text: String) { errorDescription = text }
}

/// Reports a download's progress; the async URLSession calls have no callback for it.
private final class DownloadWatcher: NSObject, URLSessionTaskDelegate {
    private let report: (Double) -> Void
    private var observation: NSKeyValueObservation?

    init(_ report: @escaping (Double) -> Void) { self.report = report }

    func urlSession(_ session: URLSession, didCreateTask task: URLSessionTask) {
        observation = task.progress.observe(\.fractionCompleted) { [report] progress, _ in report(progress.fractionCompleted) }
    }
}

/// Swaps an installed Dog Browser.app for the one inside a .dmg.
enum AppInstaller {
    /// False when run from the .dmg, from the checkout, from macOS's quarantine copy, or without rights to the folder.
    static func canReplace(_ app: URL) -> Bool {
        app.pathExtension == "app" && !app.path.contains("/AppTranslocation/")
            && FileManager.default.isWritableFile(atPath: app.deletingLastPathComponent().path)
            && FileManager.default.isWritableFile(atPath: app.path)
    }

    static func sha256(of file: URL) async throws -> String {
        try await Task.detached {
            let handle = try FileHandle(forReadingFrom: file)
            defer { try? handle.close() }
            var hash = SHA256()
            while let chunk = try handle.read(upToCount: 1 << 20), !chunk.isEmpty { hash.update(data: chunk) }
            return hash.finalize().map { String(format: "%02x", $0) }.joined()
        }.value
    }

    static func install(_ dmg: URL, version: AppVersion, over app: URL) async throws {
        try await Task.detached {
            let fm = FileManager.default
            let mount = fm.temporaryDirectory.appendingPathComponent("DogBrowser-dmg-" + UUID().uuidString)
            try run("/usr/bin/hdiutil", "attach", dmg.path, "-nobrowse", "-readonly", "-noautoopen", "-mountpoint", mount.path)
            defer { try? run("/usr/bin/hdiutil", "detach", mount.path, "-force") }

            // Staged on the same disk as the app, so the swap is a rename: never half an app.
            let staging = try fm.url(for: .itemReplacementDirectory, in: .userDomainMask, appropriateFor: app, create: true)
            defer { try? fm.removeItem(at: staging) }
            let new = staging.appendingPathComponent(app.lastPathComponent)
            try run("/usr/bin/ditto", mount.appendingPathComponent("Dog Browser.app").path, new.path)

            let info = NSDictionary(contentsOf: new.appendingPathComponent("Contents/Info.plist"))
            guard info?["CFBundleIdentifier"] as? String == Bundle.main.bundleIdentifier,
                  (info?["CFBundleShortVersionString"] as? String).flatMap({ AppVersion($0) }) == version else {
                throw UpdateError("O arquivo baixado não é o Dog Browser \(version).")
            }
            try run("/usr/bin/codesign", "--verify", "--deep", "--strict", new.path)
            _ = try fm.replaceItemAt(app, withItemAt: new)
        }.value
    }

    /// A small shell waits for this process to end, then opens the new app.
    static func reopenAfterQuit(_ app: URL, arguments: [String]) {
        let shell = Process()
        shell.executableURL = URL(fileURLWithPath: "/bin/sh")
        shell.arguments = ["-c", #"pid=$1; app=$2; shift 2; while kill -0 "$pid" 2>/dev/null; do sleep 0.2; done; open -n "$app" --args "$@""#, "sh",
                           String(ProcessInfo.processInfo.processIdentifier), app.path] + arguments
        try? shell.run()
    }

    private static func run(_ tool: String, _ arguments: String...) throws {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: tool)
        process.arguments = arguments
        process.standardOutput = FileHandle.nullDevice
        process.standardError = FileHandle.nullDevice
        try process.run()
        process.waitUntilExit()
        guard process.terminationStatus == 0 else {
            throw UpdateError("\((tool as NSString).lastPathComponent) falhou (código \(process.terminationStatus)).")
        }
    }
}
