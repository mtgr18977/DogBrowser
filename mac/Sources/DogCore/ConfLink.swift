import Foundation

/// Keeps a profile and a .conf file the same: the file is read when it changed since the last time,
/// and every change to a setting it covers is written back. Same behavior as on Windows and Linux.
public final class ConfLink {
    private static let pathKey = "conf.path"
    /// The file's date when it and the profile were last the same.
    private static let stampKey = "conf.syncedAt"

    private let db: SqliteStore
    private let sites: SiteRuleSet
    public private(set) var isApplying = false

    public init(db: SqliteStore, sites: SiteRuleSet) {
        self.db = db
        self.sites = sites
    }

    public var file: URL? {
        guard let path = db.getSetting(Self.pathKey), !path.isEmpty else { return nil }
        return URL(fileURLWithPath: path)
    }

    /// An existing file is loaded; otherwise one is created from the current settings. Returns the lines it did not understand.
    public func link(_ file: URL, profileName: String) throws -> [String] {
        var warnings: [String] = []
        if FileManager.default.fileExists(atPath: file.path) {
            warnings = try apply(file)
        } else {
            try export(to: file, profileName: profileName)
        }
        db.setSetting(Self.pathKey, file.path)
        rememberDate()
        return warnings
    }

    public func unlink() { db.setSetting(Self.pathKey, "") }

    /// Reads the linked file if someone else changed it. Nil when there was nothing to read.
    public func loadIfChanged() throws -> [String]? {
        guard let file, let date = Self.date(of: file), db.getSetting(Self.stampKey) != date else { return nil }
        let warnings = try apply(file)
        rememberDate()
        return warnings
    }

    /// Writes the current settings to the linked file.
    public func write(profileName: String) throws {
        guard let file else { return }
        try export(to: file, profileName: profileName)
        rememberDate()
    }

    /// Applies any .conf file, linked or not. Values that are already the same are left alone.
    public func apply(_ file: URL) throws -> [String] {
        let data = DogConfig.parse(try String(contentsOf: file, encoding: .utf8))
        isApplying = true
        defer { isApplying = false }
        for (key, value) in data.settings where db.getSetting(key) != value { db.setSetting(key, value) }
        for rule in data.sites {
            var current = sites.rule(for: rule.domain)
            current.updatedAt = .zero
            if current != rule { sites.set(rule) }
        }
        return data.warnings
    }

    public func export(to file: URL, profileName: String) throws {
        let text = DogConfig.export(getSetting: db.getSetting, userRules: sites.userRules, profileName: profileName)
        // A symbolic link (dotfiles) stays a link: the file it points to is the one replaced.
        try text.write(to: file.resolvingSymlinksInPath(), atomically: true, encoding: .utf8)
    }

    private func rememberDate() {
        if let file, let date = Self.date(of: file) { db.setSetting(Self.stampKey, date) }
    }

    private static func date(of file: URL) -> String? {
        let attributes = try? FileManager.default.attributesOfItem(atPath: file.resolvingSymlinksInPath().path)
        return (attributes?[.modificationDate] as? Date).map { Stamp(date: $0).iso }
    }
}
