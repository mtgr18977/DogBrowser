import Foundation

/// Which addresses Dog opens on behalf of a page, a sync file or an imported file: web
/// addresses only. A page must not make Dog open file://, javascript: or an app's scheme
/// without asking. What the user types is not filtered here. Same rules as UrlSafety.cs.
public enum UrlSafety {
    /// True for an absolute http or https address with a host.
    public static func isWeb(_ url: String?) -> Bool {
        guard let s = url?.trimmingCharacters(in: .whitespacesAndNewlines), !s.isEmpty,
              let u = URL(string: s), let scheme = u.scheme?.lowercased(),
              scheme == "http" || scheme == "https", let host = u.host, !host.isEmpty else { return false }
        return true
    }

    /// A web address or about:blank (the empty page a popup starts with).
    public static func isWebOrBlank(_ url: String?) -> Bool {
        isWeb(url) || (url?.trimmingCharacters(in: .whitespaces).lowercased().hasPrefix("about:blank") ?? false)
    }

    /// The address when it is safe to keep from an outside source (sync, import), otherwise nil.
    public static func webOrNil(_ url: String?) -> String? { isWebOrBlank(url) ? url : nil }

    /// A search template is an http(s) address with {0} where the search goes.
    public static func isValidSearchTemplate(_ template: String?) -> Bool {
        guard let t = template, t.contains("{0}") else { return false }
        return isWeb(t.replacingOccurrences(of: "{0}", with: "dog"))
    }

    private static let internalSchemes: Set<String> = [
        "http", "https", "file", "javascript", "vbscript", "data", "blob", "about", "webkit",
        "view-source", "filesystem", "ws", "wss",
    ]

    /// mailto:, zoommtg:, msteams:... an app on the Mac opens it (after asking the user).
    public static func isExternalApp(_ url: String?) -> Bool {
        guard let s = url?.trimmingCharacters(in: .whitespacesAndNewlines), let scheme = URL(string: s)?.scheme?.lowercased(),
              scheme.count > 1 else { return false }
        return !internalSchemes.contains(scheme)
    }
}
