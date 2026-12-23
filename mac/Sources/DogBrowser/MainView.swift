import AppKit
import DogCore
import SwiftUI
import WebKit

struct MainView: View {
    @EnvironmentObject var model: BrowserModel
    @Environment(\.colorScheme) var scheme

    var body: some View {
        let theme = DogTheme(model.appearance, scheme: scheme)
        NavigationSplitView(columnVisibility: $model.sidebarVisibility) {
            SidebarView()
                .navigationSplitViewColumnWidth(min: 200, ideal: sidebarWidth, max: 640)
        } detail: {
            DetailView()
                .toolbar { BrowserToolbar() }
        }
        .tint(theme.accentColor)
        .accentColor(theme.accentColor)
        .overlay(alignment: .top) {
            if model.commandBoxVisible {
                CommandBox()
                    .padding(.top, 60)
                    .transition(.move(edge: .top).combined(with: .opacity))
            }
        }
        .overlay(alignment: .bottom) {
            if let toast = model.toast {
                Text(toast)
                    .font(.callout)
                    .padding(.horizontal, 14).padding(.vertical, 8)
                    .background(.regularMaterial, in: Capsule())
                    .padding(.bottom, 18)
                    .transition(.opacity)
            }
        }
        .animation(.easeOut(duration: 0.15), value: model.commandBoxVisible)
        .animation(.easeOut(duration: 0.2), value: model.toast)
        .sheet(isPresented: $model.historyVisible) { HistoryView() }
        .sheet(isPresented: $model.importBookmarksVisible) { ImportBookmarksView() }
        .modifier(EmojiPrompt())
        .frame(minWidth: 760, minHeight: 480)
    }

    private var sidebarWidth: CGFloat {
        CGFloat(Int(model.db.getSetting("layout.sidebarWidth") ?? "") ?? 280)
    }
}

/// Escolher emoji: a small prompt, as on Windows. ⌃⌘Space opens the system's picker.
struct EmojiPrompt: ViewModifier {
    @EnvironmentObject var model: BrowserModel
    @State private var text = ""

    func body(content: Content) -> some View {
        content
            .alert("Emoji", isPresented: Binding(get: { model.emojiId != nil }, set: { if !$0 { model.emojiId = nil } }), presenting: model.emojiId) { id in
                TextField("Emoji", text: $text)
                Button("Salvar") { model.setEmoji(id, text) }
                Button("Cancelar", role: .cancel) {}
            } message: { _ in
                Text("⌃⌘Espaço abre os emojis do sistema. Deixe vazio para remover.")
            }
            .onChange(of: model.emojiId) { id in text = id.flatMap(model.trails.get)?.emoji ?? "" }
    }
}

/// The page, or a short hint when a farejada or folder is selected.
struct DetailView: View {
    @EnvironmentObject var model: BrowserModel
    @Environment(\.colorScheme) var scheme

    var body: some View {
        let theme = DogTheme(model.appearance, scheme: scheme)
        ZStack(alignment: .top) {
            if let node = model.currentNode, node.kind == .page {
                WebContainer(webView: model.pages.shownView)
            } else {
                VStack(spacing: 14) {
                    Image(systemName: "pawprint.fill")
                        .font(.system(size: 44))
                        .foregroundStyle(theme.accentColor)
                    Text(model.currentNode?.displayTitle ?? "Dog Browser")
                        .font(.title2.weight(.semibold))
                    Text(model.isPrivate ? PrivateWindow.explanation : "Digite um endereço ou uma busca para começar esta farejada.")
                        .foregroundStyle(.secondary)
                        .multilineTextAlignment(.center)
                        .frame(maxWidth: 520)
                    Button("Abrir endereço  ⌘L") { model.openCommandBox() }
                        .buttonStyle(.borderedProminent)
                        .controlSize(.large)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(theme.palette.page.color)
            }
            if model.isLoading, model.currentNode?.kind == .page {
                GeometryReader { geo in
                    Rectangle()
                        .fill(theme.accentColor)
                        .frame(width: geo.size.width * max(0.08, model.progress), height: 2)
                        .animation(.linear(duration: 0.2), value: model.progress)
                }
                .frame(height: 2)
            }
            if model.findVisible, model.currentNode?.kind == .page {
                FindBar()
                    .padding(12)
                    .frame(maxWidth: .infinity, alignment: .trailing)
            }
        }
    }
}

/// Hosts the current page's WKWebView; swapping pages only swaps the subview.
struct WebContainer: NSViewRepresentable {
    let webView: DogWebView?

    func makeNSView(context: Context) -> NSView {
        let v = NSView()
        v.wantsLayer = true
        return v
    }

    func updateNSView(_ container: NSView, context: Context) {
        guard let webView else {
            container.subviews.forEach { $0.removeFromSuperview() }
            return
        }
        if webView.superview !== container {
            container.subviews.forEach { $0.removeFromSuperview() }
            webView.frame = container.bounds
            webView.autoresizingMask = [.width, .height]
            container.addSubview(webView)
            DispatchQueue.main.async { webView.window?.makeFirstResponder(webView) }
        }
    }
}

struct BrowserToolbar: ToolbarContent {
    @EnvironmentObject var model: BrowserModel

    var body: some ToolbarContent {
        ToolbarItemGroup(placement: .navigation) {
            Button { model.goBack() } label: { Image(systemName: "chevron.left") }
                .help("Voltar (⌘[)")
                .disabled(!model.canGoBack)
            Button { model.goForward() } label: { Image(systemName: "chevron.right") }
                .help("Avançar (⌘])")
                .disabled(!model.canGoForward)
        }
        ToolbarItem(placement: .principal) {
            AddressButton()
        }
        ToolbarItemGroup(placement: .primaryAction) {
            Button { model.isLoading ? model.stopLoading() : model.reload() } label: {
                Image(systemName: model.isLoading ? "xmark" : "arrow.clockwise")
            }
            .help(model.isLoading ? "Parar" : "Recarregar (⌘R)")
            Button { model.toggleReader() } label: {
                Image(systemName: model.readerOpen ? "book.fill" : "book")
                    .opacity(model.readerOpen || model.looksReadable ? 1 : 0.5)
            }
            .help(model.readerOpen ? "Sair do modo de leitura (⇧⌘R ou Esc)"
                : model.looksReadable ? "Modo de leitura (⇧⌘R)"
                : "Modo de leitura (⇧⌘R). Esta página não parece um artigo, mas dá para tentar.")
            .disabled(!UrlSafety.isWeb(model.pageUrl))
            SiteMenu()
            DownloadsButton(downloads: model.downloads)
        }
    }
}

/// The address: shows the site, opens the address box on click.
struct AddressButton: View {
    @EnvironmentObject var model: BrowserModel

    var body: some View {
        Button { model.openCommandBox(prefill: model.pageUrl) } label: {
            HStack(spacing: 6) {
                Image(systemName: model.pageUrl.hasPrefix("https") ? "lock.fill" : isInsecure ? "exclamationmark.triangle" : "magnifyingglass")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                Text(displayText)
                    .lineLimit(1)
                    .truncationMode(.middle)
                    .foregroundStyle(model.pageUrl.isEmpty ? .secondary : .primary)
            }
            .frame(minWidth: 260, idealWidth: 460, maxWidth: 560)
            .padding(.horizontal, 10)
            .padding(.vertical, 4)
            .background(RoundedRectangle(cornerRadius: 7).fill(Color(nsColor: .quaternaryLabelColor).opacity(0.5)))
        }
        .buttonStyle(.plain)
        .help("Abrir endereço ou buscar (⌘L)")
    }

    private var displayText: String {
        if model.pageUrl.isEmpty { return "Buscar ou digitar endereço" }
        let site = UrlNormalizer.hostOf(model.pageUrl) ?? model.pageUrl
        return isInsecure ? "Não seguro · \(site)" : site
    }

    /// http on the internet (not localhost): what is typed there can be read on the way.
    private var isInsecure: Bool {
        guard model.pageUrl.lowercased().hasPrefix("http://"), let host = URL(string: model.pageUrl)?.host else { return false }
        return !(host == "localhost" || host == "127.0.0.1" || host == "::1")
    }
}

/// Per-site rules for the current page: ad blocker, links in place, popups.
struct SiteMenu: View {
    @EnvironmentObject var model: BrowserModel

    var body: some View {
        let rule = model.currentSiteRule
        let host = UrlNormalizer.hostOf(model.pageUrl)
        let on = model.adblock.enabled && !rule.adblockPaused
        Menu {
            if let host {
                Text(host)
                if on {
                    Text(model.blockedCount == 1 ? "1 item bloqueado nesta página" : "\(model.blockedCount) itens bloqueados nesta página")
                }
                Toggle("Bloqueador ativo neste site", isOn: Binding(
                    get: { !rule.adblockPaused },
                    set: { on in model.updateCurrentSite { $0.adblockPaused = !on } }))
                .disabled(!model.adblock.enabled)
                Toggle("Links abrem na mesma página", isOn: Binding(
                    get: { rule.linksInPlace },
                    set: { on in model.updateCurrentSite { $0.linksInPlace = on } }))
                Picker("Janelas novas", selection: Binding(
                    get: { rule.popupPolicy },
                    set: { p in model.updateCurrentSite { $0.popupPolicy = p } })) {
                    Text("Automático").tag(PopupPolicy.auto)
                    Text("Sempre como página").tag(PopupPolicy.alwaysPage)
                    Text("Sempre como janela").tag(PopupPolicy.alwaysPopup)
                }
            } else {
                Text("Abra uma página para ver as opções do site")
            }
        } label: {
            if on && model.blockedCount > 0 {
                Label("\(model.blockedCount)", systemImage: "shield.lefthalf.filled").labelStyle(.titleAndIcon)
            } else {
                Image(systemName: on ? "shield.lefthalf.filled" : "shield.slash")
            }
        }
        .help(on ? "Itens bloqueados nesta página e opções do site" : "Opções deste site")
    }
}

/// The address box (⌘L): a URL or a search. Opens a new page at the end of the current farejada.
struct CommandBox: View {
    @EnvironmentObject var model: BrowserModel
    @FocusState private var focused: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 10) {
                Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                TextField("Endereço ou busca", text: $model.commandText)
                    .textFieldStyle(.plain)
                    .font(.system(size: 17))
                    .focused($focused)
                    .onSubmit { model.navigate(typed: model.commandText) }
                    .onExitCommand { model.commandBoxVisible = false }
            }
            Text("Enter abre como página nova nesta farejada · Esc fecha")
                .font(.caption)
                .foregroundStyle(.secondary)
        }
        .padding(14)
        .frame(width: 560)
        .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 12))
        .overlay(RoundedRectangle(cornerRadius: 12).strokeBorder(Color.primary.opacity(0.08)))
        .shadow(color: .black.opacity(0.18), radius: 24, y: 8)
        .onAppear { DispatchQueue.main.async { focused = true } }
    }
}

struct HistoryView: View {
    @EnvironmentObject var model: BrowserModel
    @Environment(\.dismiss) var dismiss
    @State private var filter = ""

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Text("Histórico").font(.title3.weight(.semibold))
                Spacer()
                Button("Limpar tudo") { model.db.clearHistory(); filter += "" }
                Button("Fechar") { dismiss() }.keyboardShortcut(.cancelAction)
            }
            .padding()
            TextField("Buscar no histórico", text: $filter)
                .textFieldStyle(.roundedBorder)
                .padding(.horizontal)
            List(model.db.recentHistory(limit: 400, matching: filter)) { entry in
                Button {
                    dismiss()
                    model.navigate(typed: entry.url)
                } label: {
                    VStack(alignment: .leading, spacing: 2) {
                        Text(entry.title.isEmpty ? entry.url : entry.title).lineLimit(1)
                        HStack {
                            Text(entry.url).lineLimit(1).truncationMode(.middle)
                            Spacer()
                            Text(entry.visitedAt.date, style: .relative)
                        }
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    }
                }
                .buttonStyle(.plain)
            }
        }
        .frame(width: 620, height: 520)
    }
}
