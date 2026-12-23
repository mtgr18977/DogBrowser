import AppKit
import DogCore
import SwiftUI

/// Launch options. `--smoke-test <file>` and `--screenshots <dir>` are used by CI; both run on a
/// throwaway folder. `--profile <name or id>` opens another profile, `--data-dir <dir>` another set of
/// profiles, and `--open <address>` a page.
enum LaunchOptions {
    static func value(after flag: String) -> String? {
        let args = CommandLine.arguments
        guard let i = args.firstIndex(of: flag), i + 1 < args.count else { return nil }
        return args[i + 1]
    }

    static var smokeTestOutput: String? { value(after: "--smoke-test") }
    static var screenshotDir: String? { value(after: "--screenshots") }

    static var isCI: Bool { smokeTestOutput != nil || screenshotDir != nil }

    static var usesDefaultDataDir: Bool { !isCI && value(after: "--data-dir") == nil }

    static var dataDir: URL {
        if let d = value(after: "--data-dir") { return URL(fileURLWithPath: d) }
        if isCI {
            return FileManager.default.temporaryDirectory.appendingPathComponent("DogBrowser-ci-" + UUID().uuidString)
        }
        return BrowserModel.defaultDataDir
    }
}

final class AppDelegate: NSObject, NSApplicationDelegate {
    static weak var model: BrowserModel?

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.regular)
        NSApp.activate(ignoringOtherApps: true)
        NSWindow.allowsAutomaticWindowTabbing = false // the tree replaces tabs
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        guard let downloads = Self.model?.downloads, downloads.activeCount > 0 else { return .terminateNow }
        let alert = NSAlert()
        alert.messageText = "Sair e cancelar os downloads?"
        alert.informativeText = downloads.activeCount == 1 ? "Um download ainda não terminou." : "\(downloads.activeCount) downloads ainda não terminaram."
        alert.addButton(withTitle: "Continuar baixando")
        alert.addButton(withTitle: "Sair")
        if alert.runModal() == .alertSecondButtonReturn { return .terminateNow }
        // The question may come from closing the window: bring it back.
        sender.windows.first { $0.canBecomeMain }?.makeKeyAndOrderFront(nil)
        return .terminateCancel
    }
}

@main
struct DogBrowserApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) var appDelegate
    @StateObject private var model: BrowserModel

    init() {
        do {
            let model = try BrowserModel(profiles: ProfileController(root: LaunchOptions.dataDir, wanted: LaunchOptions.value(after: "--profile")))
            _model = StateObject(wrappedValue: model)
            AppDelegate.model = model
        } catch {
            let alert = NSAlert()
            alert.messageText = "O Dog Browser não conseguiu abrir o perfil"
            alert.informativeText = "\(error)"
            alert.runModal()
            exit(1)
        }
    }

    var body: some Scene {
        Window("Dog Browser", id: "main") {
            MainView()
                .environmentObject(model)
                .background(WindowHook(model: model))
                .onOpenURL { url in model.profiles.openFromAnotherApp(url, in: model) } // when Dog Browser is the default browser
                .navigationTitle(model.profiles.windowTitle)
                .onAppear {
                    model.start()
                    if let address = LaunchOptions.value(after: "--open") { model.navigate(typed: address) }
                    if let out = LaunchOptions.smokeTestOutput { SmokeTest(model: model, output: out).run() }
                    if let dir = LaunchOptions.screenshotDir { ScreenshotTour(model: model, dir: dir).run() }
                }
                .onReceive(NotificationCenter.default.publisher(for: NSApplication.willTerminateNotification)) { _ in
                    model.saveState()
                    model.conf.flush()
                    model.sync.push()
                }
        }
        .defaultSize(width: 1280, height: 820)
        .windowToolbarStyle(.unified(showsTitle: false))
        .commands {
            DogCommands(model: model)
            ProfileCommands(model: model, profiles: model.profiles)
        }

        WindowGroup("Janela anônima", id: PrivateWindow.id, for: UUID.self) { _ in
            PrivateWindow(source: model)
        }
        .defaultSize(width: 1100, height: 760)
        .windowToolbarStyle(.unified(showsTitle: false))
        .handlesExternalEvents(matching: []) // links from other apps go to the normal window

        Settings {
            SettingsView().environmentObject(model)
        }
    }
}

struct DogCommands: Commands {
    @ObservedObject var model: BrowserModel
    @Environment(\.openWindow) private var openWindow

    /// The window in front: a command there must never open a page in another one.
    private var target: BrowserModel { FrontWindow.model ?? model }

    var body: some Commands {
        SidebarCommands()
        CommandGroup(after: .appInfo) {
            Button("Procurar atualizações…") { model.updates.checkNow() }
        }
        CommandGroup(replacing: .newItem) {
            Button("Abrir endereço…") { target.openCommandBox() }
                .keyboardShortcut("l")
            Button("Nova página") { target.openCommandBox() }
                .keyboardShortcut("t")
            Button("Nova farejada") { target.newTrailhead() }
                .keyboardShortcut("n", modifiers: [.command, .shift])
            Button("Nova pasta") { target.newFolder() }
            Button("Nova janela anônima") { openWindow(id: PrivateWindow.id, value: UUID()) }
                .keyboardShortcut("p", modifiers: [.command, .shift])
        }
        CommandGroup(replacing: .saveItem) {
            Button("Fechar página") { target.closeCurrent() }
                .keyboardShortcut("w")
            Button("Reabrir página fechada") { target.reopenLastClosed() }
                .keyboardShortcut("t", modifiers: [.command, .shift])
        }
        CommandGroup(after: .importExport) {
            Button("Importar favoritos…") { target.importBookmarksVisible = true }
            Button("Importar farejada (Markdown da área de transferência)") { target.importMarkdown() }
        }
        CommandGroup(after: .textEditing) {
            Button("Procurar na página…") { target.openFind() }
                .keyboardShortcut("f")
            Button("Procurar próximo") { target.findNext() }
                .keyboardShortcut("g")
            Button("Procurar anterior") { target.findNext(backwards: true) }
                .keyboardShortcut("g", modifiers: [.command, .shift])
        }
        CommandGroup(after: .sidebar) {
            Button("Buscar nas farejadas") {
                target.sidebarVisibility = .all
                NotificationCenter.default.post(name: .dogFocusSearch, object: target)
            }
            .keyboardShortcut("f", modifiers: [.command, .shift])
            Divider()
            Button("Recarregar página") { target.reload() }
                .keyboardShortcut("r")
            Button("Modo de leitura") { target.toggleReader() }
                .keyboardShortcut("r", modifiers: [.command, .shift])
            Button("Aumentar") { target.zoom(1.1) }
                .keyboardShortcut("+")
            Button("Diminuir") { target.zoom(1 / 1.1) }
                .keyboardShortcut("-")
            Button("Tamanho real") { target.zoom(nil) }
                .keyboardShortcut("0")
            Divider()
        }
        CommandMenu("Navegar") {
            Button("Voltar") { target.goBack() }
                .keyboardShortcut("[")
            Button("Avançar") { target.goForward() }
                .keyboardShortcut("]")
            Divider()
            Button("Próxima página") { target.nextPage(backwards: false) }
                .keyboardShortcut(.tab, modifiers: .control)
            Button("Página anterior") { target.nextPage(backwards: true) }
                .keyboardShortcut(.tab, modifiers: [.control, .shift])
            Button("Página de origem") { target.parentPage() }
                .keyboardShortcut(.upArrow, modifiers: [.command, .option])
            Divider()
            Button("Histórico") { target.historyVisible = true }
                .keyboardShortcut("y")
            Button("Downloads") { target.downloads.panelVisible.toggle() }
                .keyboardShortcut("l", modifiers: [.command, .option])
        }
    }
}

struct ProfileCommands: Commands {
    let model: BrowserModel
    @ObservedObject var profiles: ProfileController

    var body: some Commands {
        CommandMenu("Perfil") {
            ForEach(profiles.all) { profile in
                Toggle(profile.displayName, isOn: Binding(get: { profile.id == profiles.current.id },
                                                          set: { _ in if profile.id != profiles.current.id { profiles.open(profile) } }))
            }
            Divider()
            Button("Novo perfil…") { profiles.askNew() }
            Button("Renomear este perfil…") { profiles.askRename() }
            Menu("Apagar um perfil") {
                ForEach(profiles.all.filter { !$0.isDefault && $0.id != profiles.current.id }) { profile in
                    Button("\(profile.displayName)…") { profiles.askDelete(profile, model) }
                }
            }
            .disabled(!profiles.all.contains { !$0.isDefault && $0.id != profiles.current.id })
        }
    }
}
