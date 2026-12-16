import Foundation

/// Turns a URL into the key used to find a page that is already open, so that
/// opening the same address focuses the existing node instead of duplicating it.
public enum UrlNormalizer {
    // Query parameters that only track where a click came from.
    static let trackingParams: Set<String> = [
        "fbclid", "gclid", "dclid", "gbraid", "wbraid", "msclkid", "mc_cid", "mc_eid",
        "igshid", "yclid", "_hsenc", "_hsmi", "ref_src", "si",
    ]

    /// The normalized key, or nil if the URL is not http(s). http and https are one page; the fragment is dropped.
    public static func normalize(_ url: String?) -> String? {
        guard let raw = url?.trimmingCharacters(in: .whitespaces), !raw.isEmpty,
              let c = URLComponents(string: raw), let scheme = c.scheme?.lowercased(),
              scheme == "http" || scheme == "https", var host = c.host?.lowercased(), !host.isEmpty else { return nil }
        if host.hasPrefix("www.") { host.removeFirst(4) }
        var path = c.percentEncodedPath
        if path.isEmpty { path = "/" }
        if path.count > 1 && path.hasSuffix("/") {
            while path.count > 1 && path.hasSuffix("/") { path.removeLast() }
        }
        let defaultPort = scheme == "http" ? 80 : 443
        let port = c.port.map { $0 == defaultPort ? "" : ":\($0)" } ?? ""
        return "\(host)\(port)\(path)\(normalizeQuery(c.percentEncodedQuery))"
    }

    public static func areSamePage(_ a: String?, _ b: String?) -> Bool {
        guard let na = normalize(a) else { return false }
        return na == normalize(b)
    }

    /// The host used for per-site rules (lowercase, no "www.").
    public static func hostOf(_ url: String?) -> String? {
        guard let url, let host = URLComponents(string: url.trimmingCharacters(in: .whitespaces))?.host?.lowercased(), !host.isEmpty else { return nil }
        return host.hasPrefix("www.") ? String(host.dropFirst(4)) : host
    }

    private static func normalizeQuery(_ query: String?) -> String {
        guard let query, !query.isEmpty else { return "" }
        let kept = query.split(separator: "&", omittingEmptySubsequences: true).filter { pair in
            let name = pair.split(separator: "=", maxSplits: 1, omittingEmptySubsequences: false).first.map(String.init)?.lowercased() ?? ""
            return !name.hasPrefix("utm_") && !trackingParams.contains(name)
        }
        return kept.isEmpty ? "" : "?" + kept.joined(separator: "&")
    }
}

/// Turns what the user typed in the address box into a URL.
public enum CommandParser {
    public static let defaultSearchTemplate = "https://duckduckgo.com/?q={0}"

    private static let hostPattern = try! NSRegularExpression(
        pattern: #"^([\p{L}\p{N}-]+\.)+[\p{L}]{2,}(:\d+)?([/?#].*)?$|^\d{1,3}(\.\d{1,3}){3}(:\d+)?([/?#].*)?$"#, options: [.caseInsensitive])
    /// RFC 3986 unreserved characters, the only ones .NET's Uri.EscapeDataString leaves alone.
    private static let unreserved = CharacterSet(charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~")
    private static let localPattern = try! NSRegularExpression(pattern: #"^localhost(:\d+)?([/?#].*)?$"#, options: [.caseInsensitive])

    /// The input itself if it is a URL, "https://" + input if it looks like a host, otherwise a search.
    public static func toUrl(_ input: String, searchTemplate: String = defaultSearchTemplate) -> String {
        let text = input.trimmingCharacters(in: .whitespacesAndNewlines)
        if text.isEmpty { return "about:blank" }
        let lower = text.lowercased()
        if ["http://", "https://", "file://", "about:"].contains(where: { lower.hasPrefix($0) }) && !text.contains(" ") {
            return text
        }
        let range = NSRange(text.startIndex..., in: text)
        if !text.contains(" ") && hostPattern.firstMatch(in: text, range: range) != nil { return "https://" + text }
        if !text.contains(" ") && localPattern.firstMatch(in: text, range: range) != nil { return "http://" + text }
        let escaped = text.addingPercentEncoding(withAllowedCharacters: unreserved) ?? text
        let template = UrlSafety.isValidSearchTemplate(searchTemplate) ? searchTemplate : defaultSearchTemplate
        return template.replacingOccurrences(of: "{0}", with: escaped)
    }
}

/// Where a navigation came from.
public enum NavigationOrigin: Sendable {
    /// The page script reported a click on a link, before the page navigated.
    case linkClick
    /// The page asked for a new window: target=_blank or window.open.
    case newWindow
    /// The user typed an address or a search.
    case typed
}

/// Modifier keys held during the click.
public struct LinkModifiers: OptionSet, Sendable {
    public let rawValue: Int
    public init(rawValue: Int) { self.rawValue = rawValue }
    /// Shift: open as a sibling (side trail) instead of a child.
    public static let shift = LinkModifiers(rawValue: 1)
    /// Cmd or middle click: open as a new page even on links-in-place sites.
    public static let command = LinkModifiers(rawValue: 2)
    /// Option: open a duplicate even if the address is already open.
    public static let option = LinkModifiers(rawValue: 4)
}

public struct NavigationRequest {
    public var targetUrl: String
    public var sourceNodeId: Int64?
    public var origin: NavigationOrigin
    public var modifiers: LinkModifiers = []
    /// window.open was called with a size or position (typical of OAuth and payment popups).
    public var hasWindowFeatures = false
    /// The farejada shown in the window, for typed addresses.
    public var currentTrailheadId: Int64?

    public init(targetUrl: String, sourceNodeId: Int64?, origin: NavigationOrigin, modifiers: LinkModifiers = [],
                hasWindowFeatures: Bool = false, currentTrailheadId: Int64? = nil) {
        self.targetUrl = targetUrl; self.sourceNodeId = sourceNodeId; self.origin = origin; self.modifiers = modifiers
        self.hasWindowFeatures = hasWindowFeatures; self.currentTrailheadId = currentTrailheadId
    }
}

public enum RouteAction: Equatable, Sendable {
    /// Let the current page navigate; the node's URL is updated afterwards.
    case stayInPage
    /// The address is already open: show that node instead of duplicating it.
    case focusExisting
    /// Create a page under the source page.
    case createChild
    /// Create a page right after the source page, under the same parent.
    case createSibling
    /// Create a page at the end of the current farejada.
    case createInTrailhead
    /// Open a temporary window outside the tree (login, payment) that keeps window.opener.
    case openPopup
}

public struct RouteDecision: Equatable {
    public var action: RouteAction
    public var url: String
    public var nodeId: Int64?
}

/// Decides where each navigation goes in the tree; the same rules as the Windows NavigationRouter.
/// 1. A sized or blank new window is a popup outside the tree.
/// 2. An address that is already open focuses that node, unless Option asks for a duplicate.
/// 3. A typed address becomes a new page at the end of the current farejada.
/// 4. Any other link or new window becomes a child of the source page (Shift: a sibling).
public final class NavigationRouter {
    let store: TrailStore
    let rules: SiteRuleSet

    public init(store: TrailStore, rules: SiteRuleSet) { self.store = store; self.rules = rules }

    public func decide(_ req: NavigationRequest) -> RouteDecision {
        let source = req.sourceNodeId.flatMap(store.get)
        let url = req.targetUrl.trimmingCharacters(in: .whitespaces)
        let isBlank = url.isEmpty || url.lowercased().hasPrefix("about:blank")

        if req.origin == .newWindow {
            let popup: Bool
            switch rules.rule(for: source?.url).popupPolicy {
            case .alwaysPopup: popup = true
            case .alwaysPage: popup = isBlank // a blank window still needs its opener
            case .auto: popup = req.hasWindowFeatures || isBlank
            }
            if popup { return RouteDecision(action: .openPopup, url: url, nodeId: source?.id) }
        }

        if let source, req.origin == .linkClick, UrlNormalizer.areSamePage(source.url, url), !req.modifiers.contains(.option) {
            return RouteDecision(action: .stayInPage, url: url, nodeId: source.id)
        }

        if !req.modifiers.contains(.option), let existing = store.findOpenPage(byUrl: url, excluding: source?.id) {
            return RouteDecision(action: .focusExisting, url: url, nodeId: existing.id)
        }

        guard let source, req.origin != .typed else {
            let trailhead = req.currentTrailheadId ?? source.flatMap { store.trailhead(of: $0.id)?.id }
            return RouteDecision(action: .createInTrailhead, url: url, nodeId: trailhead)
        }

        if req.modifiers.contains(.shift) && source.kind == .page {
            return RouteDecision(action: .createSibling, url: url, nodeId: source.id)
        }
        return RouteDecision(action: .createChild, url: url, nodeId: source.id)
    }

    /// Applies a decision to the store. Returns the node to show, or nil for stayInPage and openPopup.
    @discardableResult
    public func apply(_ d: RouteDecision) -> TrailNode? {
        switch d.action {
        case .focusExisting: return d.nodeId.flatMap(store.get)
        case .createChild: return store.addChildPage(parentId: d.nodeId!, url: d.url)
        case .createSibling: return store.addSiblingPage(siblingId: d.nodeId!, url: d.url)
        case .createInTrailhead:
            let parent: Int64
            if let t = d.nodeId, let n = store.get(t), n.isOpen { parent = t } else { parent = store.ensureTrailhead().id }
            return store.addChildPage(parentId: parent, url: d.url)
        case .stayInPage, .openPopup: return nil
        }
    }

    @discardableResult
    public func route(_ req: NavigationRequest) -> TrailNode? { apply(decide(req)) }
}
