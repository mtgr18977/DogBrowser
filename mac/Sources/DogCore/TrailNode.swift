import Foundation

/// What a node in the Farejadas tree represents. Raw values match the Windows SQLite file.
public enum NodeKind: Int, Codable, Sendable {
    /// A web page. Has a URL.
    case page = 0
    /// The root of a farejada: a named starting point that holds pages.
    case trailhead = 1
    /// A folder that groups farejadas or pages. Has no URL.
    case folder = 2

    /// The sync file writes enums as camelCase strings ("page"), like .NET's JsonStringEnumConverter.
    var jsonName: String {
        switch self {
        case .page: return "page"
        case .trailhead: return "trailhead"
        case .folder: return "folder"
        }
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.singleValueContainer()
        if let n = try? c.decode(Int.self), let k = NodeKind(rawValue: n) {
            self = k
            return
        }
        switch try c.decode(String.self).lowercased() {
        case "page": self = .page
        case "trailhead": self = .trailhead
        case "folder": self = .folder
        default: throw DecodingError.dataCorruptedError(in: c, debugDescription: "Unknown node kind")
        }
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.singleValueContainer()
        try c.encode(jsonName)
    }
}

/// One node of the tree. The tree is the only navigation model: there are no tabs.
public final class TrailNode: Identifiable {
    public internal(set) var id: Int64 = 0
    /// Stable identity across computers (local ids differ per device).
    public internal(set) var uid: String = ""
    /// When a synced field last changed (title, URL, place in the tree, closed state...).
    public internal(set) var updatedAt: Stamp = .zero
    public internal(set) var parentId: Int64?
    /// Order among siblings. Fractional so a move only rewrites one row.
    public internal(set) var sortKey: Double = 0
    public internal(set) var kind: NodeKind = .page
    public internal(set) var title: String = ""
    public internal(set) var url: String?
    public internal(set) var faviconUrl: String?
    public internal(set) var emoji: String?
    public internal(set) var note: String?
    public internal(set) var createdAt: Stamp = .zero
    public internal(set) var lastVisitedAt: Stamp?
    /// Set when the node (or an ancestor) was closed. Cleared by undo.
    public internal(set) var closedAt: Stamp?
    public internal(set) var scrollY: Double = 0

    public init() {}

    public var isOpen: Bool { closedAt == nil }

    /// The label shown in the sidebar: emoji, title, or URL as a fallback.
    public var displayTitle: String {
        let text = !title.trimmingCharacters(in: .whitespaces).isEmpty ? title : (url ?? "")
        guard let e = emoji, !e.isEmpty else { return text }
        return "\(e) \(text)"
    }

    public func clone() -> TrailNode {
        let n = TrailNode()
        n.id = id; n.uid = uid; n.updatedAt = updatedAt; n.parentId = parentId; n.sortKey = sortKey
        n.kind = kind; n.title = title; n.url = url; n.faviconUrl = faviconUrl; n.emoji = emoji
        n.note = note; n.createdAt = createdAt; n.lastVisitedAt = lastVisitedAt; n.closedAt = closedAt
        n.scrollY = scrollY
        return n
    }
}

/// A node as written to the sync file: identified by its uid, the parent by the parent's uid.
public struct RemoteNode: Codable, Equatable, Sendable {
    public var uid: String
    public var parentUid: String?
    public var sortKey: Double
    public var kind: NodeKind
    public var title: String
    public var url: String?
    public var emoji: String?
    public var note: String?
    public var faviconUrl: String?
    public var createdAt: Stamp
    public var closedAt: Stamp?
    public var updatedAt: Stamp

    public init(uid: String, parentUid: String?, sortKey: Double, kind: NodeKind, title: String, url: String?,
                emoji: String?, note: String?, faviconUrl: String?, createdAt: Stamp, closedAt: Stamp?, updatedAt: Stamp) {
        self.uid = uid; self.parentUid = parentUid; self.sortKey = sortKey; self.kind = kind; self.title = title
        self.url = url; self.emoji = emoji; self.note = note; self.faviconUrl = faviconUrl
        self.createdAt = createdAt; self.closedAt = closedAt; self.updatedAt = updatedAt
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        uid = try c.decode(String.self, forKey: .uid)
        parentUid = try c.decodeIfPresent(String.self, forKey: .parentUid)
        sortKey = try c.decodeIfPresent(Double.self, forKey: .sortKey) ?? 0
        kind = try c.decodeIfPresent(NodeKind.self, forKey: .kind) ?? .page
        title = try c.decodeIfPresent(String.self, forKey: .title) ?? ""
        url = try c.decodeIfPresent(String.self, forKey: .url)
        emoji = try c.decodeIfPresent(String.self, forKey: .emoji)
        note = try c.decodeIfPresent(String.self, forKey: .note)
        faviconUrl = try c.decodeIfPresent(String.self, forKey: .faviconUrl)
        createdAt = try c.decodeIfPresent(Stamp.self, forKey: .createdAt) ?? .zero
        closedAt = try c.decodeIfPresent(Stamp.self, forKey: .closedAt)
        updatedAt = try c.decodeIfPresent(Stamp.self, forKey: .updatedAt) ?? .zero
    }
}

/// A node deleted for good, so other computers delete it too.
public struct Tombstone: Codable, Equatable, Sendable {
    public var uid: String
    public var deletedAt: Stamp
    public init(uid: String, deletedAt: Stamp) { self.uid = uid; self.deletedAt = deletedAt }
}

public enum TrailChangeKind: Sendable { case added, updated, moved, closed, reopened, deleted }

/// Sent by TrailStore after every change, already persisted.
public struct TrailChange {
    public let kind: TrailChangeKind
    public let node: TrailNode
    public let oldParentId: Int64?
}
