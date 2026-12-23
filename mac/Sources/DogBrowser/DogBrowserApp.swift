import AppKit
import DogCore
import SwiftUI

/// Launch options. `--smoke-test <file>` and `--screenshots <dir>` are used by CI; both run on a
/// throwaway profile. `--data-dir <dir>` picks another profile folder.
enum LaunchOptions {
    static func value(after flag: String) -> String? {
        let args = CommandLine.arguments
        guard let i = args.firstIndex(of: flag), i + 1 < args.count else { return nil }
        return args[i + 1]
    }

    static var smokeTestOutput: String? { value(after: "--smoke-test") }
    static var screenshotDir: String? { value(after: "--screenshots") }

    static var dataDir: URL {
        if let d = value(after: "--data-dir") { return URL(fileURLWithPath: d) }
        if smokeTestOutput != nil || screenshotDir != nil {
            return FileManager.default.temporaryDirectory.appendingPathComponent("DogBrowser-ci-" + UUID().uuidString)
        }
        return BrowserModel.defaultDataDir
    }
}

final class AppDelegate: NSObject, NSApplicationDelegate {
    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.regular)
        NSApp.activate(ignoringOtherApps: true)
        NSWindow.allowsAutomaticWindowTabbing = false // the tree replaces tabs
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }
}

@main
struct DogBrowserApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) var appDelegate
    @StateObject private var model: BrowserModel

    init() {
        do {
            let model = try BrowserModel(dataDir: LaunchOptions.dataDir)
            _model = StateObject(wrappedValue: model)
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
                .onAppear {
                    model.start()
                    if let out = LaunchOptions.smokeTestOutput { SmokeTest(model: model, output: out).run() }
                    if let dir = LaunchOptions.screenshotDir { ScreenshotTour(model: model, dir: dir).run() }
                }
                .onReceive(NotificationCenter.default.publisher(for: NSApplication.willTerminateNotification)) { _ in
                    model.saveState()
                    model.sync.push()
                }
        }
        .defaultSize(width: 1280, height: 820)
        .windowToolbarStyle(.unified(showsTitle: false))
        .commands { DogCommands(model: model) }

        Settings {
            SettingsView().environmentObject(model)
        }
    }
}

struct DogCommands: Commands {
    @ObservedObject var model: BrowserModel

    var body: some Commands {
        SidebarCommands()
        CommandGroup(replacing: .newItem) {
            Button("Abrir endereço…") { model.openCommandBox() }
                .keyboardShortcut("l")
            Button("Nova página") { model.openCommandBox() }
                .keyboardShortcut("t")
            Button("Nova farejada") { model.newTrailhead() }
                .keyboardShortcut("n", modifiers: [.command, .shift])
            Button("Nova pasta") { model.newFolder() }
        }
        CommandGroup(replacing: .saveItem) {
            Button("Fechar página") { model.closeCurrent() }
                .keyboardShortcut("w")
            Button("Reabrir página fechada") { model.reopenLastClosed() }
                .keyboardShortcut("t", modifiers: [.command, .shift])
        }
        CommandGroup(after: .importExport) {
            Button("Importar favoritos…") { model.importBookmarksVisible = true }
            Button("Importar farejada (Markdown da área de transferência)") { model.importMarkdown() }
        }
        CommandGroup(after: .textEditing) {
            Button("Procurar na página…") { model.openFind() }
                .keyboardShortcut("f")
            Button("Procurar próximo") { model.findNext() }
                .keyboardShortcut("g")
            Button("Procurar anterior") { model.findNext(backwards: true) }
                .keyboardShortcut("g", modifiers: [.command, .shift])
        }
        CommandGroup(after: .sidebar) {
            Button("Buscar nas farejadas") {
                model.sidebarVisibility = .all
                NotificationCenter.default.post(name: .dogFocusSearch, object: nil)
            }
            .keyboardShortcut("f", modifiers: [.command, .shift])
            Divider()
            Button("Recarregar página") { model.reload() }
                .keyboardShortcut("r")
            Button(model.readerOpen ? "Sair do modo de leitura" : "Modo de leitura") { model.toggleReader() }
                .keyboardShortcut("r", modifiers: [.command, .shift])
            Button("Aumentar") { model.zoom(1.1) }
                .keyboardShortcut("+")
            Button("Diminuir") { model.zoom(1 / 1.1) }
                .keyboardShortcut("-")
            Button("Tamanho real") { model.zoom(nil) }
                .keyboardShortcut("0")
            Divider()
        }
        CommandMenu("Navegar") {
            Button("Voltar") { model.goBack() }
                .keyboardShortcut("[")
            Button("Avançar") { model.goForward() }
                .keyboardShortcut("]")
            Divider()
            Button("Próxima página") { model.nextPage(backwards: false) }
                .keyboardShortcut(.tab, modifiers: .control)
            Button("Página anterior") { model.nextPage(backwards: true) }
                .keyboardShortcut(.tab, modifiers: [.control, .shift])
            Button("Página de origem") { model.parentPage() }
                .keyboardShortcut(.upArrow, modifiers: [.command, .option])
            Divider()
            Button("Histórico") { model.historyVisible = true }
                .keyboardShortcut("y")
        }
    }
}
