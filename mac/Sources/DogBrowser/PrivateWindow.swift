import AppKit
import DogCore
import SwiftUI

/// A window that forgets everything when it closes. It starts with the settings of the normal
/// window; its tree, history, cookies and logins are its own and only in memory.
struct PrivateWindow: View {
    static let id = "private"
    static let explanation = """
        Janela anônima

        Ao fechar esta janela, o Dog esquece as farejadas, o histórico, os cookies e os logins dela. Os arquivos baixados ficam.

        Os sites, a rede que você usa e o seu provedor de internet ainda podem ver o que você acessa.
        """

    @StateObject private var model: BrowserModel

    @MainActor
    init(source: BrowserModel) {
        _model = StateObject(wrappedValue: BrowserModel(privateFrom: source))
    }

    var body: some View {
        MainView()
            .environmentObject(model)
            .focusedSceneObject(model)
            .handlesExternalEvents(preferring: [], allowing: [])
            .background(WindowHook(model: model))
            .onAppear {
                model.start()
                SmokeTest.privateModel = model
            }
    }
}

/// Reaches the NSWindow: macOS must not save it to reopen later, and closing it ends its pages.
private struct WindowHook: NSViewRepresentable {
    let model: BrowserModel

    final class HookView: NSView {
        var model: BrowserModel?
        private var closing: NSObjectProtocol?

        override func viewDidMoveToWindow() {
            super.viewDidMoveToWindow()
            guard let window, closing == nil else { return }
            window.isRestorable = false
            closing = NotificationCenter.default.addObserver(forName: NSWindow.willCloseNotification, object: window, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated {
                    self?.model?.endPrivateWindow()
                    self?.model = nil
                }
            }
        }

        deinit { closing.map(NotificationCenter.default.removeObserver) }
    }

    func makeNSView(context: Context) -> HookView {
        let view = HookView()
        view.model = model
        return view
    }

    func updateNSView(_ view: HookView, context: Context) {}
}
