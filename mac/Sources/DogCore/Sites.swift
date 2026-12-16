import Foundation

/// How a new window opened by a page is treated. Raw values match the Windows SQLite file.
public enum PopupPolicy: Int, Codable, Sendable, CaseIterable {
    /// Sized windows and windows the opener needs (OAuth, payment) become popups; others become pages.
    case auto = 0
    /// Every new window becomes a page in the tree.
    case alwaysPage = 1
    /// Every new window opens as a temporary popup.
    case alwaysPopup = 2

    var jsonName: String {
        switch self {
        case .auto: return "auto"
        case .alwaysPage: return "alwaysPage"
        case .alwaysPopup: return "alwaysPopup"
        }
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.singleValueContainer()
        if let n = try? c.decode(Int.self), let p = PopupPolicy(rawValue: n) {
            self = p
            return
        }
        switch try c.decode(String.self).lowercased() {
        case "alwayspage": self = .alwaysPage
        case "alwayspopup": self = .alwaysPopup
        default: self = .auto
        }
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.singleValueContainer()
        try c.encode(jsonName)
    }
}

/// Per-site behavior. Matches the domain and all its subdomains.
public struct SiteRule: Equatable, Sendable {
    public var domain: String
    public var linksInPlace: Bool
    public var adblockPaused: Bool
    public var popupPolicy: PopupPolicy
    /// When the user last changed this rule (zero for built-in rules). Used by sync.
    public var updatedAt: Stamp

    public init(domain: String, linksInPlace: Bool = false, adblockPaused: Bool = false, popupPolicy: PopupPolicy = .auto, updatedAt: Stamp = .zero) {
        self.domain = domain; self.linksInPlace = linksInPlace; self.adblockPaused = adblockPaused
        self.popupPolicy = popupPolicy; self.updatedAt = updatedAt
    }
}

/// The per-site rules, with built-in defaults for web apps where opening every
/// link as a new page would be wrong (mail clients, chat apps, video sites).
public final class SiteRuleSet {
    public static let defaults: [SiteRule] = [
        "mail.google.com", "calendar.google.com", "docs.google.com", "drive.google.com", "accounts.google.com",
        "youtube.com", "fastmail.com", "claude.ai", "outlook.live.com", "outlook.office.com", "web.whatsapp.com",
    ].map { SiteRule(domain: $0, linksInPlace: true) }

    private var rules: [String: SiteRule] = [:]

    /// A rule changed (by the user or by sync).
    public var onChange: ((SiteRule) -> Void)?

    public init(userRules: [SiteRule] = []) {
        for r in Self.defaults { rules[r.domain.lowercased()] = r }
        for r in userRules { rules[r.domain.lowercased()] = r }
    }

    public var all: [SiteRule] { Array(rules.values) }

    /// The most specific rule for a URL or host ("mail.google.com" beats "google.com").
    public func rule(for urlOrHost: String?) -> SiteRule {
        guard let urlOrHost else { return SiteRule(domain: "") }
        let host = urlOrHost.contains("://") ? UrlNormalizer.hostOf(urlOrHost) : urlOrHost.lowercased()
        guard var h = host, !h.isEmpty else { return SiteRule(domain: "") }
        let original = h
        while true {
            if let r = rules[h] { return r }
            guard let dot = h.firstIndex(of: "."), h.index(after: dot) < h.endIndex else { break }
            h = String(h[h.index(after: dot)...])
        }
        return SiteRule(domain: original)
    }

    /// Saves a rule the user changed now.
    @discardableResult
    public func set(_ rule: SiteRule) -> SiteRule {
        var r = rule
        r.domain = r.domain.lowercased()
        r.updatedAt = .now()
        rules[r.domain] = r
        onChange?(r)
        return r
    }

    /// User-changed rules (not the built-in defaults), for sync and .conf.
    public var userRules: [SiteRule] { rules.values.filter { !$0.updatedAt.isZero } }

    /// Merges rules from another computer; the most recent change per domain wins. Returns the rules that changed.
    @discardableResult
    public func merge(_ remote: [SiteRule]) -> [SiteRule] {
        var changed: [SiteRule] = []
        for r in remote {
            guard !r.domain.isEmpty, !r.updatedAt.isZero else { continue }
            let key = r.domain.lowercased()
            if let local = rules[key], local.updatedAt >= r.updatedAt { continue }
            rules[key] = r
            changed.append(r)
            onChange?(r)
        }
        return changed
    }

    /// Domains with links-in-place on, for the injected page script.
    public var linksInPlaceDomains: [String] { rules.values.filter(\.linksInPlace).map(\.domain).sorted() }
}
