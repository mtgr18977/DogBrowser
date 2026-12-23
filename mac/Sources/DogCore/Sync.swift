import Foundation

/// A site rule in the sync file.
public struct SyncSiteRule: Codable, Equatable, Sendable {
    public var domain: String
    public var linksInPlace: Bool
    public var adblockPaused: Bool
    public var popupPolicy: PopupPolicy
    public var updatedAt: Stamp

    public init(_ r: SiteRule) {
        domain = r.domain; linksInPlace = r.linksInPlace; adblockPaused = r.adblockPaused; popupPolicy = r.popupPolicy; updatedAt = r.updatedAt
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        domain = try c.decode(String.self, forKey: .domain)
        linksInPlace = try c.decodeIfPresent(Bool.self, forKey: .linksInPlace) ?? false
        adblockPaused = try c.decodeIfPresent(Bool.self, forKey: .adblockPaused) ?? false
        popupPolicy = try c.decodeIfPresent(PopupPolicy.self, forKey: .popupPolicy) ?? .auto
        updatedAt = try c.decodeIfPresent(Stamp.self, forKey: .updatedAt) ?? .zero
    }

    public var rule: SiteRule { SiteRule(domain: domain, linksInPlace: linksInPlace, adblockPaused: adblockPaused, popupPolicy: popupPolicy, updatedAt: updatedAt) }
}

/// What one computer writes to the shared folder ("dogbrowser-sync/1", the Windows format):
/// its whole tree (closed pages included), deletions, user site rules and synced settings.
/// Each computer writes only its own file and reads everyone else's.
public struct SyncDocument: Codable, Sendable {
    public static let currentFormat = "dogbrowser-sync/1"

    public var format: String = SyncDocument.currentFormat
    public var deviceId: String
    public var deviceName: String = ""
    public var writtenAt: Stamp = .zero
    public var nodes: [RemoteNode] = []
    public var tombstones: [Tombstone] = []
    public var siteRules: [SyncSiteRule] = []
    public var settings: [SyncedSetting] = []

    public init(deviceId: String, deviceName: String, writtenAt: Stamp, nodes: [RemoteNode], tombstones: [Tombstone],
                siteRules: [SyncSiteRule], settings: [SyncedSetting]) {
        self.deviceId = deviceId; self.deviceName = deviceName; self.writtenAt = writtenAt; self.nodes = nodes
        self.tombstones = tombstones; self.siteRules = siteRules; self.settings = settings
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        format = try c.decodeIfPresent(String.self, forKey: .format) ?? SyncDocument.currentFormat
        deviceId = try c.decodeIfPresent(String.self, forKey: .deviceId) ?? ""
        deviceName = try c.decodeIfPresent(String.self, forKey: .deviceName) ?? ""
        writtenAt = try c.decodeIfPresent(Stamp.self, forKey: .writtenAt) ?? .zero
        nodes = try c.decodeIfPresent([RemoteNode].self, forKey: .nodes) ?? []
        tombstones = try c.decodeIfPresent([Tombstone].self, forKey: .tombstones) ?? []
        siteRules = try c.decodeIfPresent([SyncSiteRule].self, forKey: .siteRules) ?? []
        settings = try c.decodeIfPresent([SyncedSetting].self, forKey: .settings) ?? []
    }

    public func toJson() -> Data {
        let enc = JSONEncoder()
        enc.outputFormatting = [.withoutEscapingSlashes]
        return (try? enc.encode(self)) ?? Data()
    }

    /// Parses a sync file. Nil if it is not one, or from a newer, unknown format.
    /// .NET reads property names case-insensitively, so this accepts PascalCase too.
    public static func parse(_ data: Data) -> SyncDocument? {
        let dec = JSONDecoder()
        dec.keyDecodingStrategy = .custom { keys in
            let last = keys.last!.stringValue
            return AnyKey(last.prefix(1).lowercased() + last.dropFirst())
        }
        guard let doc = try? dec.decode(SyncDocument.self, from: data), doc.format == currentFormat, !doc.deviceId.isEmpty else { return nil }
        return doc
    }

    struct AnyKey: CodingKey {
        var stringValue: String
        var intValue: Int? { nil }
        init(_ s: String) { stringValue = s }
        init?(stringValue: String) { self.stringValue = stringValue }
        init?(intValue: Int) { return nil }
    }
}

/// The outcome of a pull.
public struct SyncResult: Equatable {
    public var merged = 0, siteRules = 0, settings = 0, devices = 0, unreadable = 0
    public var changedAnything: Bool { merged + siteRules + settings > 0 }
}

/// Syncs through a folder that a cloud client keeps in sync (Google Drive for desktop, iCloud Drive,
/// Dropbox...). Same files and rules as Windows, so a Mac and a PC can share one folder.
/// Use from the main thread, like TrailStore.
public final class FolderSync {
    /// Settings that follow the user between computers. Device-specific ones (folder, device id) do not.
    public static let syncedSettingKeys: Set<String> = ["adblock.enabled", "search.template"]
    /// Settings under these prefixes also sync (theme, accent color, reading mode...).
    public static let syncedSettingPrefixes = ["appearance.", ReaderSettings.keyPrefix]

    public static func isSyncedSetting(_ key: String) -> Bool {
        syncedSettingKeys.contains(key) || syncedSettingPrefixes.contains { key.hasPrefix($0) }
    }

    public static let filePrefix = "dog-"
    public static let fileExtension = ".json"
    public static let maxFileBytes = 64 * 1024 * 1024

    public let folder: URL
    public let deviceId: String
    public let deviceName: String
    private let trails: TrailStore
    private let sites: SiteRuleSet
    private let db: SqliteStore
    private let clock: () -> Stamp

    public private(set) var lastPush: Stamp?
    public private(set) var lastPull: Stamp?

    /// A synced setting changed because of another computer.
    public var settingChanged: ((SyncedSetting) -> Void)?

    public init(folder: URL, deviceId: String, deviceName: String, trails: TrailStore, sites: SiteRuleSet, db: SqliteStore,
                clock: @escaping () -> Stamp = { .now() }) {
        self.folder = folder; self.deviceId = deviceId; self.deviceName = deviceName
        self.trails = trails; self.sites = sites; self.db = db; self.clock = clock
    }

    public var ownFile: URL { folder.appendingPathComponent(Self.filePrefix + deviceId + Self.fileExtension) }

    /// True for files written by other computers.
    public func isOtherDeviceFile(_ url: URL) -> Bool {
        let name = url.lastPathComponent.lowercased()
        return name.hasPrefix(Self.filePrefix) && name.hasSuffix(Self.fileExtension)
            && url.standardizedFileURL.path.lowercased() != ownFile.standardizedFileURL.path.lowercased()
    }

    /// Reads every other computer's file and merges it in.
    @discardableResult
    public func pull() -> SyncResult {
        var result = SyncResult()
        guard let files = try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil) else { return result }
        for file in files.sorted(by: { $0.lastPathComponent < $1.lastPathComponent }) where isOtherDeviceFile(file) {
            // A real file is a few MB at most; a huge one is skipped instead of filling memory.
            let size = (try? file.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0
            guard size <= Self.maxFileBytes, let data = try? Data(contentsOf: file), let doc = SyncDocument.parse(data), doc.deviceId != deviceId else {
                result.unreadable += 1 // being written by the cloud client, or not a sync file
                continue
            }
            result.devices += 1
            result.merged += trails.applyRemote(doc.nodes, tombstones: doc.tombstones)
            let changedRules = sites.merge(doc.siteRules.map(\.rule))
            for r in changedRules { db.saveSiteRule(r) }
            result.siteRules += changedRules.count
            result.settings += mergeSettings(doc.settings)
        }
        lastPull = clock()
        return result
    }

    /// Writes this computer's file atomically, so readers never see half a file.
    public func push() throws {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let doc = SyncDocument(deviceId: deviceId, deviceName: deviceName, writtenAt: clock(),
                               nodes: trails.exportForSync(), tombstones: trails.tombstones,
                               siteRules: sites.userRules.map(SyncSiteRule.init),
                               settings: db.loadSettings().filter { Self.isSyncedSetting($0.key) })
        let temp = folder.appendingPathComponent(".\(Self.filePrefix)\(deviceId).tmp")
        try doc.toJson().write(to: temp)
        if FileManager.default.fileExists(atPath: ownFile.path) {
            _ = try FileManager.default.replaceItemAt(ownFile, withItemAt: temp)
        } else {
            try FileManager.default.moveItem(at: temp, to: ownFile)
        }
        lastPush = doc.writtenAt
    }

    private func mergeSettings(_ remote: [SyncedSetting]) -> Int {
        var local: [String: SyncedSetting] = [:]
        for s in db.loadSettings() { local[s.key] = s }
        var count = 0
        for r in remote where Self.isSyncedSetting(r.key) {
            if let l = local[r.key], l.updatedAt >= r.updatedAt { continue }
            db.setSetting(r.key, r.value, updatedAt: r.updatedAt)
            settingChanged?(r)
            count += 1
        }
        return count
    }

    /// The folder Google Drive for desktop mirrors on a Mac ("Meu Drive" / "My Drive" under
    /// ~/Library/CloudStorage/GoogleDrive-<account>), with a "DogBrowser" folder inside.
    /// Nil if Google Drive for desktop does not seem to be installed.
    public static func detectGoogleDriveFolder(home: URL = FileManager.default.homeDirectoryForCurrentUser) -> URL? {
        let names = ["Meu Drive", "My Drive", "Mi unidad", "Mon Drive", "Meine Ablage"]
        let fm = FileManager.default
        var roots: [URL] = []
        let cloud = home.appendingPathComponent("Library/CloudStorage")
        if let items = try? fm.contentsOfDirectory(at: cloud, includingPropertiesForKeys: nil) {
            roots += items.filter { $0.lastPathComponent.hasPrefix("GoogleDrive") }.sorted { $0.path < $1.path }
        }
        roots.append(home.appendingPathComponent("Google Drive"))
        roots.append(URL(fileURLWithPath: "/Volumes/GoogleDrive"))
        for root in roots {
            for name in names {
                let candidate = root.appendingPathComponent(name)
                var isDir: ObjCBool = false
                if fm.fileExists(atPath: candidate.path, isDirectory: &isDir), isDir.boolValue {
                    return candidate.appendingPathComponent("DogBrowser")
                }
            }
        }
        return nil
    }
}
