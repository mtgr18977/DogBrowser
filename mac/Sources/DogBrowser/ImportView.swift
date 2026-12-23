import DogCore
import SwiftUI
import UniformTypeIdentifiers

/// Importar favoritos: the browsers found on this Mac, or a file any browser exports.
struct ImportBookmarksView: View {
    @EnvironmentObject var model: BrowserModel
    @Environment(\.dismiss) var dismiss
    @State private var sources: [BookmarkSource] = []
    @State private var chosen: String?
    @State private var error: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Importar favoritos").font(.title3.weight(.semibold))
            Text(sources.isEmpty
                ? "Não achei favoritos do Chrome, Edge, Brave, Vivaldi, Arc ou Chromium neste Mac. Escolha um arquivo de favoritos exportado (HTML)."
                : "Os favoritos viram uma farejada nova, com as mesmas pastas. Nada muda no outro navegador.")
                .fixedSize(horizontal: false, vertical: true)
            if !sources.isEmpty {
                Picker("Navegador", selection: $chosen) {
                    ForEach(sources) { Text($0.displayName).tag(Optional($0.id)) }
                }
                .pickerStyle(.radioGroup)
                .labelsHidden()
            }
            Text("Safari e Firefox: exporte os favoritos em HTML e use Escolher arquivo.")
                .font(.caption).foregroundStyle(.secondary)
            if let error { Text(error).foregroundStyle(.red).fixedSize(horizontal: false, vertical: true) }
            HStack {
                Button("Escolher arquivo…") { chooseFile() }
                Spacer()
                Button("Cancelar") { dismiss() }.keyboardShortcut(.cancelAction)
                Button("Importar") {
                    guard let source = sources.first(where: { $0.id == chosen }) else { return }
                    let several = sources.filter { $0.browser == source.browser }.count > 1
                    run(source.file, title: "Favoritos do \(several ? source.displayName : source.browser)")
                }
                .keyboardShortcut(.defaultAction)
                .disabled(chosen == nil)
            }
        }
        .padding(20)
        .frame(width: 440)
        .onAppear {
            sources = BookmarkImport.findSources()
            chosen = sources.first?.id
        }
    }

    private func chooseFile() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.html, .json, .data]
        guard panel.runModal() == .OK, let url = panel.url else { return }
        run(url, title: "Favoritos importados")
    }

    private func run(_ file: URL, title: String) {
        do {
            if try model.importBookmarks(from: file, title: title) { dismiss() } else { error = "Não encontrei nenhum link nesse arquivo." }
        } catch is BookmarkImport.ReadError {
            error = "Esse arquivo não é de favoritos."
        } catch {
            self.error = "Não consegui ler os favoritos: \(error.localizedDescription)"
        }
    }
}
