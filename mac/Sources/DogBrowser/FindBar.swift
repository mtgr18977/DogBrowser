import SwiftUI

/// Procurar na página (⌘F): Enter goes to the next match, ⇧Enter to the previous one, Esc closes.
struct FindBar: View {
    @EnvironmentObject var model: BrowserModel
    @FocusState private var focused: Bool

    var body: some View {
        HStack(spacing: 8) {
            Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
            TextField("Procurar na página", text: $model.findText)
                .textFieldStyle(.plain)
                .frame(width: 190)
                .focused($focused)
                .onSubmit { model.findNext(backwards: NSEvent.modifierFlags.contains(.shift)) }
                .onExitCommand { model.closeFind() }
            if model.findFailed {
                Text("Nada encontrado").font(.caption).foregroundStyle(.secondary)
            }
            Button { model.findNext(backwards: true) } label: { Image(systemName: "chevron.up") }
                .help("Anterior (⇧⌘G)")
            Button { model.findNext() } label: { Image(systemName: "chevron.down") }
                .help("Próximo (⌘G)")
            Button { model.closeFind() } label: { Image(systemName: "xmark") }
                .help("Fechar (Esc)")
        }
        .buttonStyle(.borderless)
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
        .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 9))
        .overlay(RoundedRectangle(cornerRadius: 9).strokeBorder(Color.primary.opacity(0.08)))
        .shadow(color: .black.opacity(0.15), radius: 12, y: 4)
        .onAppear { focus() }
        .onChange(of: model.findFocusRequest) { _ in focus() }
        .onChange(of: focused) { now in
            // Taking the focus makes WebKit drop the page's selection, so a search in the box runs again after it.
            if now { DispatchQueue.main.asyncAfter(deadline: .now() + 0.2) { model.findTyped() } }
        }
        .onChange(of: model.findText) { _ in model.findTyped() }
    }

    private func focus() {
        if focused { model.findTyped() } else { DispatchQueue.main.async { focused = true } }
    }
}
