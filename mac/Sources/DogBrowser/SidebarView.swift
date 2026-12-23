import AppKit
import DogCore
import SwiftUI
import UniformTypeIdentifiers

/// The Farejadas tree: no tabs, every page sits under the page it was opened from.
struct SidebarView: View {
    @EnvironmentObject var model: BrowserModel
    @Environment(\.colorScheme) var scheme
    @Environment(\.openWindow) private var openWindow
    @FocusState private var searchFocused: Bool

    var body: some View {
        let theme = DogTheme(model.appearance, scheme: scheme)
        VStack(spacing: 0) {
            if model.isPrivate {
                Label("Janela anônima", systemImage: "eyeglasses")
                    .font(.callout.weight(.semibold))
                    .foregroundStyle(theme.accentColor)
                    .padding(.top, 6)
            } else {
                ProfileLabel(profiles: model.profiles, color: theme.accentColor)
            }
            searchField
                .padding(.horizontal, 10)
                .padding(.top, 6)
                .padding(.bottom, 8)
            ScrollView {
                LazyVStack(spacing: 1) {
                    if model.searchText.trimmingCharacters(in: .whitespaces).isEmpty {
                        ForEach(model.rows) { row in
                            TreeRowView(row: row, theme: theme)
                        }
                    } else {
                        searchResults(theme)
                    }
                }
                .padding(.horizontal, 8)
                .padding(.bottom, 8)
            }
            Divider()
            UpdateBanner(updates: model.updates)
            HStack(spacing: 4) {
                Button { model.newTrailhead() } label: {
                    Label("Nova farejada", systemImage: "plus")
                }
                .buttonStyle(.borderless)
                .help("Nova farejada (⇧⌘N)")
                Spacer()
                Menu {
                    Button("Nova pasta") { model.newFolder() }
                    Button("Reabrir página fechada") { model.reopenLastClosed() }
                    Button("Histórico") { model.historyVisible = true }
                    Button("Downloads") { model.downloads.panelVisible = true }
                    Button("Nova janela anônima") { openWindow(id: PrivateWindow.id, value: UUID()) }
                    Divider()
                    Button("Importar favoritos…") { model.importBookmarksVisible = true }
                    Button("Importar farejada (Markdown da área de transferência)") { model.importMarkdown() }
                } label: {
                    Image(systemName: "ellipsis.circle")
                }
                .menuStyle(.borderlessButton)
                .menuIndicator(.hidden)
                .fixedSize()
                if !model.isPrivate { SettingsButton() }
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 8)
        }
        .background(GeometryReader { geo in
            Color.clear.onChange(of: Int(geo.size.width)) { w in SidebarWidthSaver.shared.save(w, model) }
        })
        .onReceive(NotificationCenter.default.publisher(for: .dogFocusSearch, object: model)) { _ in searchFocused = true }
    }

    private var searchField: some View {
        HStack(spacing: 6) {
            Image(systemName: "magnifyingglass").foregroundStyle(.secondary).font(.callout)
            TextField("Buscar nas farejadas", text: $model.searchText)
                .textFieldStyle(.plain)
                .focused($searchFocused)
                .onExitCommand { model.searchText = "" }
            if !model.searchText.isEmpty {
                Button { model.searchText = "" } label: { Image(systemName: "xmark.circle.fill") }
                    .buttonStyle(.plain)
                    .foregroundStyle(.secondary)
            }
        }
        .padding(.horizontal, 8)
        .padding(.vertical, 5)
        .background(RoundedRectangle(cornerRadius: 7).fill(Color(nsColor: .quaternaryLabelColor).opacity(0.45)))
    }

    @ViewBuilder
    private func searchResults(_ theme: DogTheme) -> some View {
        let results = model.searchResults
        if results.isEmpty {
            Text("Nada encontrado").foregroundStyle(.secondary).padding(.top, 20)
        }
        ForEach(results, id: \.node.id) { r in
            Button {
                if r.isClosed { model.trails.reopen(r.node.id) }
                model.searchText = ""
                model.select(r.node.id)
            } label: {
                HStack(spacing: 8) {
                    NodeIcon(kind: r.node.kind, faviconUrl: r.node.faviconUrl, theme: theme)
                    VStack(alignment: .leading, spacing: 1) {
                        Text(r.node.displayTitle).lineLimit(1)
                        Text(((r.isClosed ? ["Fechada"] : []) + r.path).joined(separator: " › "))
                            .font(.caption).foregroundStyle(.secondary).lineLimit(1)
                    }
                    Spacer(minLength: 0)
                }
                .padding(.horizontal, 8).padding(.vertical, 5)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
        }
    }
}

/// Which profile this window is, when it is not the default one.
private struct ProfileLabel: View {
    @ObservedObject var profiles: ProfileController
    let color: Color

    var body: some View {
        if !profiles.current.isDefault {
            Text(profiles.current.displayName)
                .font(.callout.weight(.semibold))
                .foregroundStyle(color)
                .lineLimit(1)
                .padding(.horizontal, 12)
                .padding(.top, 6)
        }
    }
}

/// "Versão nova", above the footer, until it is installed or dismissed.
struct UpdateBanner: View {
    @ObservedObject var updates: UpdateController

    var body: some View {
        if let update = updates.available {
            HStack(spacing: 8) {
                VStack(alignment: .leading, spacing: 2) {
                    Text("Versão \(update.version.description) disponível").font(.callout.weight(.medium))
                    if let progress = updates.progress {
                        ProgressView(value: progress).controlSize(.small)
                    } else {
                        Text("O Dog fecha e abre de novo").font(.caption).foregroundStyle(.secondary)
                    }
                }
                .lineLimit(1)
                Spacer(minLength: 0)
                if updates.progress == nil {
                    Button("Atualizar") { updates.install() }
                    Button { updates.dismiss() } label: { Image(systemName: "xmark") }
                        .buttonStyle(.borderless)
                        .help("Agora não")
                }
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 8)
            Divider()
        }
    }
}

extension Notification.Name {
    static let dogFocusSearch = Notification.Name("dogFocusSearch")
}

/// Saves the sidebar width (layout.sidebarWidth, the same key as Windows) a moment after a resize.
@MainActor
final class SidebarWidthSaver {
    static let shared = SidebarWidthSaver()
    private var work: DispatchWorkItem?
    func save(_ width: Int, _ model: BrowserModel) {
        guard width >= 200, width <= 640, !model.isPrivate, model.db.getSetting("layout.sidebarWidth") != String(width) else { return }
        work?.cancel()
        let w = DispatchWorkItem { model.db.setSetting("layout.sidebarWidth", String(width)) }
        work = w
        DispatchQueue.main.asyncAfter(deadline: .now() + 1, execute: w)
    }
}

struct SettingsButton: View {
    var body: some View {
        if #available(macOS 14, *) {
            SettingsLink { Image(systemName: "gearshape") }
                .buttonStyle(.borderless)
                .help("Ajustes (⌘,)")
        } else {
            Button { NSApp.sendAction(Selector(("showSettingsWindow:")), to: nil, from: nil) } label: { Image(systemName: "gearshape") }
                .buttonStyle(.borderless)
                .help("Ajustes (⌘,)")
        }
    }
}

struct TreeRowView: View {
    @EnvironmentObject var model: BrowserModel
    let row: TreeRow
    let theme: DogTheme
    @State private var hovering = false
    @State private var dropPlace: TrailStore.DropPlace?
    @State private var editText = ""
    @FocusState private var editing: Bool

    var body: some View {
        let selected = model.currentId == row.id
        HStack(spacing: 6) {
            Group {
                if row.hasChildren {
                    Button { model.toggleExpanded(row.id) } label: {
                        Image(systemName: "chevron.right")
                            .font(.system(size: 10, weight: .semibold))
                            .rotationEffect(.degrees(row.isExpanded ? 90 : 0))
                            .foregroundStyle(.secondary)
                            .frame(width: 14, height: 14)
                            .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                } else {
                    Color.clear.frame(width: 14, height: 14)
                }
            }
            NodeIcon(kind: row.kind, faviconUrl: row.faviconUrl, theme: theme)
            if model.renamingId == row.id {
                TextField("Nome", text: $editText)
                    .textFieldStyle(.plain)
                    .focused($editing)
                    .onSubmit { model.rename(row.id, to: editText) }
                    .onExitCommand { model.renamingId = nil }
                    .onAppear {
                        editText = model.trails.get(row.id)?.title ?? ""
                        DispatchQueue.main.async { editing = true }
                    }
            } else {
                Text(row.title.isEmpty ? "Carregando…" : row.title)
                    .lineLimit(1)
                    .truncationMode(.tail)
                    .fontWeight(row.kind == .page ? .regular : .semibold)
                    .foregroundStyle(selected ? theme.accentColor : .primary)
            }
            Spacer(minLength: 0)
            if hovering && model.renamingId != row.id {
                Button { model.close(row.id) } label: {
                    Image(systemName: "xmark")
                        .font(.system(size: 9, weight: .bold))
                        .foregroundStyle(.secondary)
                        .frame(width: 16, height: 16)
                        .background(Circle().fill(Color.primary.opacity(0.07)))
                }
                .buttonStyle(.plain)
                .help(row.kind == .page ? "Fechar página e as que saíram dela (⌘W)" : "Fechar")
            }
        }
        .padding(.leading, CGFloat(row.depth) * 14 + 4)
        .padding(.trailing, 6)
        .frame(height: Self.height)
        .background(
            RoundedRectangle(cornerRadius: 6)
                .fill(selected ? theme.selected : (hovering ? theme.hover : .clear))
        )
        .contentShape(Rectangle())
        .onHover { hovering = $0 }
        .onTapGesture(count: 2) { if row.kind != .page { model.renamingId = row.id } }
        .simultaneousGesture(TapGesture().onEnded { model.select(row.id) })
        .overlay(MiddleClickCatcher { model.close(row.id) })
        .overlay { dropMark }
        .onDrag {
            let item = NSItemProvider()
            let payload = Data(String(row.id).utf8)
            // Only this app sees it: the row means nothing elsewhere.
            item.registerDataRepresentation(forTypeIdentifier: UTType.dogNode.identifier, visibility: .ownProcess) { done in
                done(payload, nil)
                return nil
            }
            return item
        }
        .onDrop(of: [.dogNode], delegate: RowDrop(target: row.id, place: $dropPlace, model: model))
        .contextMenu { contextMenu }
        .help(row.url ?? row.title)
    }

    static let height: CGFloat = 28

    /// Where the dragged item will land: a line above or below, or a frame around the row.
    @ViewBuilder
    private var dropMark: some View {
        switch dropPlace {
        case .into:
            RoundedRectangle(cornerRadius: 6).strokeBorder(theme.accentColor, lineWidth: 2)
        case .before, .after:
            Rectangle().fill(theme.accentColor).frame(height: 2)
                .padding(.leading, CGFloat(row.depth) * 14 + 4)
                .frame(maxHeight: .infinity, alignment: dropPlace == .before ? .top : .bottom)
        case nil:
            EmptyView()
        }
    }

    @ViewBuilder
    private var contextMenu: some View {
        Button("Renomear") { model.renamingId = row.id }
        Button("Escolher emoji…") { model.emojiId = row.id }
        Button("Copiar como Markdown") { model.copyMarkdown(row.id) }
        if row.kind == .page, let url = row.url {
            Button("Copiar endereço") {
                NSPasteboard.general.clearContents()
                NSPasteboard.general.setString(url, forType: .string)
            }
            Button("Abrir no navegador padrão") { if let u = URL(string: url) { NSWorkspace.shared.open(u) } }
        }
        Divider()
        Button("Mover para cima") { model.moveUpDown(row.id, by: -1) }
        Button("Mover para baixo") { model.moveUpDown(row.id, by: 1) }
        Divider()
        Button(row.hasChildren ? "Fechar com as páginas abaixo" : "Fechar") { model.close(row.id) }
    }
}

extension UTType {
    /// A row dragged inside the sidebar: its node id. Declared in Info.plist.
    static let dogNode = UTType(exportedAs: "io.github.mtgr18977.dogbrowser.node")
}

/// Drops a dragged row before, into or after this one, by where the pointer is over it.
@MainActor
struct RowDrop: DropDelegate {
    let target: Int64
    @Binding var place: TrailStore.DropPlace?
    let model: BrowserModel

    static func place(at y: CGFloat) -> TrailStore.DropPlace {
        y < TreeRowView.height * 0.25 ? .before : y > TreeRowView.height * 0.75 ? .after : .into
    }

    func dropEntered(info: DropInfo) { place = Self.place(at: info.location.y) }

    func dropUpdated(info: DropInfo) -> DropProposal? {
        place = Self.place(at: info.location.y)
        return DropProposal(operation: .move)
    }

    func dropExited(info: DropInfo) { place = nil }

    func performDrop(info: DropInfo) -> Bool {
        let place = Self.place(at: info.location.y)
        self.place = nil
        guard let item = info.itemProviders(for: [.dogNode]).first else { return false }
        _ = item.loadDataRepresentation(forTypeIdentifier: UTType.dogNode.identifier) { data, _ in
            guard let data, let id = Int64(String(decoding: data, as: UTF8.self)) else { return }
            Task { @MainActor in model.drop(id, on: target, place) }
        }
        return true
    }
}

/// The page's favicon, a paw for farejadas, a folder for folders.
struct NodeIcon: View {
    let kind: NodeKind
    let faviconUrl: String?
    let theme: DogTheme

    var body: some View {
        Group {
            switch kind {
            case .trailhead:
                Image(systemName: "pawprint.fill").foregroundStyle(theme.accentColor)
            case .folder:
                Image(systemName: "folder").foregroundStyle(.secondary)
            case .page:
                FaviconView(url: faviconUrl)
            }
        }
        .font(.system(size: 12))
        .frame(width: 16, height: 16)
    }
}

/// Favicons, cached in memory for the session.
struct FaviconView: View {
    let url: String?
    @StateObject private var loader = FaviconLoader()

    var body: some View {
        Group {
            if let image = loader.image {
                Image(nsImage: image).resizable().interpolation(.high).aspectRatio(contentMode: .fit)
            } else {
                Image(systemName: "globe").foregroundStyle(.secondary)
            }
        }
        .onAppear { loader.load(url) }
        .onChange(of: url) { loader.load($0) }
    }
}

@MainActor
final class FaviconLoader: ObservableObject {
    private static let cache = NSCache<NSString, NSImage>()
    @Published var image: NSImage?
    private var current: String?

    func load(_ url: String?) {
        guard url != current else { return }
        current = url
        // Only from the web: a favicon address can come from another computer's sync file.
        guard let url, UrlSafety.isWeb(url), let u = URL(string: url) else { image = nil; return }
        if let cached = Self.cache.object(forKey: url as NSString) { image = cached; return }
        image = nil
        Task {
            guard let (data, _) = try? await URLSession.shared.data(from: u), let img = NSImage(data: data) else { return }
            Self.cache.setObject(img, forKey: url as NSString)
            if self.current == url { self.image = img }
        }
    }
}

/// Middle click on a row closes it, like a tab.
struct MiddleClickCatcher: NSViewRepresentable {
    let action: () -> Void
    func makeNSView(context: Context) -> CatcherView { CatcherView(action: action) }
    func updateNSView(_ v: CatcherView, context: Context) { v.action = action }

    final class CatcherView: NSView {
        var action: () -> Void
        init(action: @escaping () -> Void) { self.action = action; super.init(frame: .zero) }
        required init?(coder: NSCoder) { fatalError() }
        override func otherMouseUp(with event: NSEvent) { if event.buttonNumber == 2 { action() } else { super.otherMouseUp(with: event) } }
        // Let every other click through to SwiftUI.
        override func hitTest(_ point: NSPoint) -> NSView? {
            guard let e = NSApp.currentEvent, e.type == .otherMouseDown || e.type == .otherMouseUp else { return nil }
            return super.hitTest(point)
        }
    }
}
