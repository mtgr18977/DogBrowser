import AppKit
import DogCore
import SwiftUI
import UniformTypeIdentifiers

/// Ajustes (⌘,): the same options as the Windows settings page, laid out the Mac way.
struct SettingsView: View {
    @EnvironmentObject var model: BrowserModel
    @Environment(\.colorScheme) var scheme

    var body: some View {
        TabView {
            AppearanceSettingsView().tabItem { Label("Aparência", systemImage: "paintpalette") }
            BrowsingSettingsView().tabItem { Label("Navegação", systemImage: "safari") }
            SyncSettingsView().tabItem { Label("Sincronização", systemImage: "arrow.triangle.2.circlepath") }
            ConfSettingsView().tabItem { Label("Arquivo .conf", systemImage: "doc.text") }
        }
        .frame(width: 520)
        .padding(20)
        .tint(DogTheme(model.appearance, scheme: scheme).accentColor)
    }
}

struct AppearanceSettingsView: View {
    @EnvironmentObject var model: BrowserModel
    @Environment(\.colorScheme) var scheme

    var body: some View {
        let a = model.appearance
        Form {
            Picker("Tema", selection: Binding(get: { a.theme }, set: { var n = a; n.theme = $0; model.setAppearance(n) })) {
                Text("Igual ao sistema").tag(ThemeMode.system)
                Text("Claro").tag(ThemeMode.light)
                Text("Escuro").tag(ThemeMode.dark)
            }
            .pickerStyle(.segmented)
            LabeledContent("Cor de destaque") {
                HStack(spacing: 10) {
                    ForEach(Accents.all) { accent in
                        let selected = accent.id == a.accent.id
                        Button { var n = a; n.accentId = accent.id; model.setAppearance(n) } label: {
                            Circle()
                                .fill(accent.color(dark: scheme == .dark).color)
                                .frame(width: 22, height: 22)
                                .overlay(Circle().strokeBorder(Color.primary.opacity(selected ? 0.9 : 0), lineWidth: 2).padding(-4))
                        }
                        .buttonStyle(.plain)
                        .help(accent.name)
                    }
                }
                .padding(.vertical, 4)
            }
            Toggle("Sites seguem o tema claro/escuro", isOn: Binding(get: { a.pagesFollowTheme }, set: { var n = a; n.pagesFollowTheme = $0; model.setAppearance(n) }))
            Text("O tema e a cor vão junto na sincronização e no arquivo .conf, então o Windows e o Mac ficam iguais.")
                .font(.caption).foregroundStyle(.secondary)
        }
    }
}

struct BrowsingSettingsView: View {
    @EnvironmentObject var model: BrowserModel

    var body: some View {
        BrowsingSettingsContent(adblock: model.adblock, updates: model.updates)
    }
}

private struct BrowsingSettingsContent: View {
    @EnvironmentObject var model: BrowserModel
    @ObservedObject var adblock: Adblocker
    @ObservedObject var updates: UpdateController
    @State private var template = ""

    static let engines: [(String, String)] = [
        ("DuckDuckGo", "https://duckduckgo.com/?q={0}"),
        ("Google", "https://www.google.com/search?q={0}"),
        ("Bing", "https://www.bing.com/search?q={0}"),
        ("Ecosia", "https://www.ecosia.org/search?q={0}"),
        ("Kagi", "https://kagi.com/search?q={0}"),
    ]

    var body: some View {
        Form {
            Section("Busca") {
                Picker("Buscador", selection: Binding(get: { model.searchTemplate }, set: { model.searchTemplate = $0; template = $0 })) {
                    ForEach(Self.engines, id: \.1) { Text($0.0).tag($0.1) }
                    if !Self.engines.contains(where: { $0.1 == model.searchTemplate }) {
                        Text("Personalizado").tag(model.searchTemplate)
                    }
                }
                TextField("Modelo ({0} é o que você digitou)", text: $template)
                    .onSubmit { if template.contains("{0}") { model.searchTemplate = template } }
            }
            Section("Atualizações") {
                Toggle("Procurar versão nova uma vez por dia", isOn: Binding(get: { updates.auto }, set: { updates.auto = $0 }))
            }
            Section("Vídeos") {
                Toggle("Vídeos do YouTube em H.264", isOn: Binding(get: { model.youtubeH264 }, set: { model.youtubeH264 = $0 }))
                Text("O Mac decodifica H.264 no hardware, e arrastar a barra do vídeo deixa imagem e som juntos. Com VP9 ou AV1 a imagem pode ficar parada enquanto o som avança. O YouTube manda H.264 até 1080p; desligue para ver em 4K.")
                    .font(.caption).foregroundStyle(.secondary)
            }
            Section("Bloqueador de anúncios") {
                Toggle("Bloquear anúncios e rastreadores", isOn: Binding(get: { adblock.enabled }, set: { adblock.enabled = $0 }))
                LabeledContent("Listas") {
                    HStack {
                        Text(adblock.status).foregroundStyle(.secondary).lineLimit(2)
                        if adblock.busy { ProgressView().controlSize(.small) }
                    }
                }
                if !adblock.youTubeStatus.isEmpty { LabeledContent("YouTube", value: adblock.youTubeStatus) }
                Button("Atualizar listas agora") { Task { await adblock.refreshAll() } }
                    .disabled(adblock.busy)
                Text("No Mac o bloqueio é feito pelo próprio WebKit (o motor do Safari), com regras geradas do EasyList e do EasyPrivacy. No YouTube entram também os scripts do uBlock Origin. Pause o bloqueador por site no escudo da barra de ferramentas.")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
        .onAppear { template = model.searchTemplate }
    }
}

struct SyncSettingsView: View {
    @EnvironmentObject var model: BrowserModel

    var body: some View {
        SyncSettingsContent(sync: model.sync)
    }
}

private struct SyncSettingsContent: View {
    @EnvironmentObject var model: BrowserModel
    @ObservedObject var sync: SyncController

    var body: some View {
        Form {
            if let folder = sync.folder {
                LabeledContent("Pasta", value: folder.path)
                LabeledContent("Situação") {
                    if let error = sync.lastError {
                        Text(error).foregroundStyle(.red)
                    } else if let last = sync.lastSync {
                        Text("Sincronizado \(last.formatted(date: .omitted, time: .shortened)) · \(sync.otherDevices) outro(s) computador(es)")
                    } else {
                        Text("Aguardando…")
                    }
                }
                HStack {
                    Button("Sincronizar agora") { sync.pull(); sync.push() }
                    Button("Mostrar no Finder") { NSWorkspace.shared.activateFileViewerSelecting([folder]) }
                    Spacer()
                    Button("Desligar") { sync.disable() }
                }
            } else {
                Text("Escolha uma pasta que o Google Drive (ou iCloud Drive, Dropbox) mantém sincronizada. Use a mesma pasta DogBrowser do Windows: as farejadas, as regras de site, o tema e a busca passam de um computador para o outro.")
                    .foregroundStyle(.secondary)
                HStack {
                    Button("Usar o Google Drive") {
                        if let folder = FolderSync.detectGoogleDriveFolder() { enable(folder) } else { model.showToast("Google Drive para computador não encontrado.") }
                    }
                    .buttonStyle(.borderedProminent)
                    Button("Escolher pasta…") { chooseFolder() }
                }
                if FolderSync.detectGoogleDriveFolder() == nil {
                    Text("O Google Drive para computador não foi encontrado em ~/Library/CloudStorage.")
                        .font(.caption).foregroundStyle(.secondary)
                }
            }
            Text("Senhas, cookies e histórico não são sincronizados.")
                .font(.caption).foregroundStyle(.secondary)
        }
    }

    private func chooseFolder() {
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.canCreateDirectories = true
        panel.prompt = "Usar esta pasta"
        if panel.runModal() == .OK, let url = panel.url { enable(url) }
    }

    /// Another profile syncs in its own folder inside the chosen one.
    private func enable(_ folder: URL) { sync.enable(model.profiles.current.syncFolder(chosen: folder)) }
}

struct ConfSettingsView: View {
    @EnvironmentObject var model: BrowserModel

    var body: some View {
        ConfSettingsContent(conf: model.conf)
    }
}

private struct ConfSettingsContent: View {
    @ObservedObject var conf: ConfController
    @State private var message: String?

    var body: some View {
        Form {
            Text("O arquivo .conf guarda tema, cor, busca, bloqueador e regras de site em português, uma linha por opção. É o mesmo formato do Windows.")
                .foregroundStyle(.secondary)
            HStack {
                Button("Exportar…") { export() }
                Button("Importar…") { importConf() }
            }
            Section("Arquivo ligado") {
                if let file = conf.file {
                    LabeledContent("Arquivo", value: file.path)
                    HStack {
                        Button("Mostrar no Finder") { NSWorkspace.shared.activateFileViewerSelecting([file]) }
                        Button("Desligar do .conf") { conf.unlink(); message = nil }
                    }
                } else {
                    Button("Ligar a um .conf…") { linkConf() }
                }
                Text("Com um arquivo ligado, o Dog lê o que você mudar nele e grava nele o que você mudar aqui. Seus comentários no arquivo se perdem quando o Dog grava.")
                    .font(.caption).foregroundStyle(.secondary)
            }
            if let message { Text(message).font(.callout) }
        }
    }

    private func export() {
        let panel = NSSavePanel()
        panel.nameFieldStringValue = "dog.conf"
        panel.allowedContentTypes = [UTType(filenameExtension: "conf") ?? .plainText]
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            try conf.export(to: url)
            message = "Exportado para \(url.lastPathComponent)."
        } catch {
            message = "Não deu para salvar: \(error.localizedDescription)"
        }
    }

    private func importConf() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [UTType(filenameExtension: "conf") ?? .plainText, .plainText]
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            show(try conf.importFile(url))
        } catch {
            message = "Não deu para ler: \(error.localizedDescription)"
        }
    }

    private func linkConf() {
        let panel = NSOpenPanel()
        panel.message = "Escolha um arquivo .conf, ou uma pasta para criar um dog.conf nela."
        panel.prompt = "Ligar"
        panel.canChooseDirectories = true
        panel.canCreateDirectories = true
        panel.allowedContentTypes = [UTType(filenameExtension: "conf") ?? .plainText, .plainText]
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            let isFolder = (try? url.resourceValues(forKeys: [.isDirectoryKey]).isDirectory) ?? false
            show(try conf.link(to: isFolder ? url.appendingPathComponent("dog.conf") : url))
        } catch {
            message = "Não deu para ligar: \(error.localizedDescription)"
        }
    }

    private func show(_ warnings: [String]) {
        message = warnings.isEmpty ? "Configurações aplicadas." : "Aplicado, com avisos:\n" + warnings.joined(separator: "\n")
    }
}
