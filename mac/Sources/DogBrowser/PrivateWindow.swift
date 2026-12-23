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
            .handlesExternalEvents(preferring: [], allowing: [])
            .background(WindowHook(model: model))
            .onAppear {
                model.start()
                SmokeTest.privateModel = model
            }
    }
}

/// The browser window used last: menu commands act on it, also while one of its login windows is in front.
@MainActor
enum FrontWindow {
    static weak var model: BrowserModel?
}

/// Reaches the NSWindow of a browser window, to know when it comes to the front. A private one must
/// also not be saved by macOS to reopen later, and closing it ends its pages.
struct WindowHook: NSViewRepresentable {
    let model: BrowserModel

    final class HookView: NSView {
        var model: BrowserModel?
        private var observers: [NSObjectProtocol] = []

        override func viewDidMoveToWindow() {
            super.viewDidMoveToWindow()
            guard let window, let model, observers.isEmpty else { return }
            if window.isKeyWindow { FrontWindow.model = model }
            observe(NSWindow.didBecomeKeyNotification, window) { FrontWindow.model = $0.model }
            guard model.isPrivate else { return }
            window.isRestorable = false
            observe(NSWindow.willCloseNotification, window) { view in
                if FrontWindow.model === view.model { FrontWindow.model = nil }
                view.model?.endPrivateWindow()
                view.model = nil
            }
        }

        private func observe(_ name: Notification.Name, _ window: NSWindow, _ action: @escaping @MainActor (HookView) -> Void) {
            observers.append(NotificationCenter.default.addObserver(forName: name, object: window, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated {
                    if let self { action(self) }
                }
            })
        }

        deinit { observers.forEach(NotificationCenter.default.removeObserver) }
    }

    func makeNSView(context: Context) -> HookView {
        let view = HookView()
        view.model = model
        return view
    }

    func updateNSView(_ view: HookView, context: Context) {}
}
