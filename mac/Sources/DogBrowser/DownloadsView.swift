import DogCore
import SwiftUI
import UniformTypeIdentifiers

/// The toolbar button: a ring fills up while something downloads. It opens the list (⌥⌘L).
struct DownloadsButton: View {
    @EnvironmentObject var model: BrowserModel
    @ObservedObject var downloads: DownloadController

    var body: some View {
        Button { downloads.panelVisible.toggle() } label: {
            Image(systemName: downloads.activeCount > 0 ? "arrow.down.circle.fill" : "arrow.down.circle")
                .overlay {
                    if let fraction = downloads.overallFraction {
                        Circle().trim(from: 0, to: fraction)
                            .stroke(Color.accentColor, lineWidth: 2)
                            .rotationEffect(.degrees(-90))
                            .padding(-3)
                    }
                }
        }
        .help(downloads.activeCount > 0 ? "Downloads: \(downloads.activeCount) em andamento (⌥⌘L)" : "Downloads (⌥⌘L)")
        .popover(isPresented: $downloads.panelVisible, arrowEdge: .bottom) {
            DownloadsView(downloads: downloads).environmentObject(model)
        }
    }
}

private struct DownloadsView: View {
    @ObservedObject var downloads: DownloadController

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text("Downloads").font(.headline)
                Spacer()
                Button("Limpar") { downloads.clearFinished() }
                    .buttonStyle(.link)
                    .disabled(downloads.items.allSatisfy(\.state.isActive))
                    .help("Tira da lista o que já terminou. Os arquivos ficam na pasta")
            }
            .padding(12)
            Divider()
            if downloads.items.isEmpty {
                Text("Nenhum download ainda").foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity).padding(.vertical, 28)
            } else {
                ScrollView {
                    LazyVStack(spacing: 0) {
                        ForEach(downloads.items) { DownloadRow(item: $0, downloads: downloads) }
                    }
                    .padding(6)
                }
                .frame(height: min(CGFloat(downloads.items.count) * 54 + 12, 380))
            }
        }
        .frame(width: 360)
    }
}

private struct DownloadRow: View {
    let item: DownloadRecord
    let downloads: DownloadController
    @State private var hovering = false

    var body: some View {
        HStack(spacing: 10) {
            Image(nsImage: NSWorkspace.shared.icon(for: UTType(filenameExtension: (item.path as NSString).pathExtension) ?? .data))
                .resizable().frame(width: 30, height: 30)
            VStack(alignment: .leading, spacing: 3) {
                Text(item.fileName).lineLimit(1).truncationMode(.middle)
                if item.state.isActive {
                    ProgressView(value: item.fraction ?? 0).progressViewStyle(.linear).controlSize(.small)
                }
                Text(status).font(.caption).foregroundStyle(.secondary).lineLimit(1).help(status)
            }
            Spacer(minLength: 0)
            buttons.buttonStyle(.borderless)
        }
        .padding(.horizontal, 8)
        .frame(height: 54)
        .background(RoundedRectangle(cornerRadius: 6).fill(Color.primary.opacity(hovering ? 0.05 : 0)))
        .contentShape(Rectangle())
        .onHover { hovering = $0 }
        .onTapGesture(count: 2) { downloads.open(item.id) }
        .contextMenu {
            Button("Abrir") { downloads.open(item.id) }.disabled(item.state != .completed)
            Button("Mostrar no Finder") { downloads.showInFinder(item.id) }
            Button("Copiar endereço") {
                NSPasteboard.general.clearContents()
                NSPasteboard.general.setString(item.url, forType: .string)
            }
            Divider()
            Button("Tirar da lista") { downloads.remove(item.id) }.disabled(item.state.isActive)
        }
    }

    @ViewBuilder
    private var buttons: some View {
        switch item.state {
        case .inProgress:
            icon("pause.fill", "Pausar") { downloads.pause(item.id) }
            icon("xmark", "Cancelar") { downloads.cancel(item.id) }
        case .paused:
            icon("play.fill", "Continuar") { downloads.resume(item.id) }
            icon("xmark", "Cancelar") { downloads.cancel(item.id) }
        case .completed:
            icon("magnifyingglass", "Mostrar no Finder") { downloads.showInFinder(item.id) }
        case .interrupted:
            if downloads.canResume(item.id) {
                icon("play.fill", "Continuar") { downloads.resume(item.id) }
            } else {
                icon("arrow.clockwise", "Baixar de novo") { downloads.retry(item.id) }.disabled(!UrlSafety.isWeb(item.url))
            }
        }
    }

    private func icon(_ name: String, _ help: String, _ action: @escaping () -> Void) -> some View {
        Button(action: action) { Image(systemName: name) }.help(help)
    }

    private var status: String {
        let received = item.receivedBytes.formatted(.byteCount(style: .file)), total = item.totalBytes.formatted(.byteCount(style: .file))
        let progress = item.totalBytes > 0 ? "\(received) de \(total)" : received
        switch item.state {
        case .inProgress: return progress
        case .paused: return "Pausado · \(progress)"
        case .completed: return total
        case .interrupted: return item.error ?? "Não terminou"
        }
    }
}
