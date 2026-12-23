import Foundation

/// Asking GitHub for a newer version. The request carries no identifier.
public struct UpdateInfo: Equatable, Sendable {
    public let version: AppVersion
    public let dmgUrl: URL
    public let size: Int64
    /// The .dmg's SHA-256 (lowercase hex), as GitHub computed it on upload.
    public let sha256: String?
    public let page: URL?

    public static let latestRelease = URL(string: "https://api.github.com/repos/mtgr18977/DogBrowser/releases/latest")!

    /// The update described by GitHub's "latest release" answer, or nil when `current` is already as new.
    public static func parse(_ data: Data, current: AppVersion) -> UpdateInfo? {
        struct Release: Decodable {
            struct Asset: Decodable {
                let name: String
                let size: Int64
                let digest: String?
                let browser_download_url: String
            }
            let tag_name: String
            let html_url: String?
            let draft: Bool?
            let prerelease: Bool?
            let assets: [Asset]
        }
        guard let r = try? JSONDecoder().decode(Release.self, from: data), r.draft != true, r.prerelease != true,
              let version = AppVersion(r.tag_name), version > current,
              let dmg = r.assets.first(where: { $0.name.hasPrefix("DogBrowser-") && $0.name.hasSuffix("-macOS.dmg") }),
              dmg.browser_download_url.hasPrefix("https://github.com/"), let url = URL(string: dmg.browser_download_url) else { return nil }
        let hex = dmg.digest.flatMap { $0.hasPrefix("sha256:") ? $0.dropFirst(7).lowercased() : nil }
        return UpdateInfo(version: version, dmgUrl: url, size: dmg.size, sha256: hex?.count == 64 ? hex : nil,
                          page: r.html_url.flatMap { $0.hasPrefix("https://github.com/") ? URL(string: $0) : nil })
    }

    /// True when the last check is older than a day, or never happened.
    public static func isDue(lastCheck: String?, now: Stamp = .now()) -> Bool {
        guard let last = lastCheck.flatMap(Stamp.parse) else { return true }
        return last.adding(seconds: 86_400) <= now
    }
}

/// "v0.1.42" or "0.1.42".
public struct AppVersion: Comparable, CustomStringConvertible, Sendable {
    let parts: [Int]

    public init?(_ text: String) {
        let numbers = (text.hasPrefix("v") ? text.dropFirst() : text[...]).split(separator: ".", omittingEmptySubsequences: false).map { Int($0) }
        guard (2...3).contains(numbers.count), numbers.allSatisfy({ $0 != nil && $0! >= 0 }) else { return nil }
        parts = numbers.map { $0! } + (numbers.count == 2 ? [0] : [])
    }

    public var description: String { parts.map(String.init).joined(separator: ".") }
    public static func < (a: AppVersion, b: AppVersion) -> Bool { a.parts.lexicographicallyPrecedes(b.parts) }
}
