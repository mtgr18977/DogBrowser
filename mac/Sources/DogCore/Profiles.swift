import Foundation

/// A profile: its own farejadas, history, settings, cookies and sign-ins, in its own window and process.
public struct Profile: Codable, Equatable, Identifiable, Sendable {
    public static let defaultId = "Default"

    public let id: String
    public var name: String
    public var emoji: String?
    /// Which of WebKit's data stores holds its cookies and sign-ins. Nil for the default profile, which uses WebKit's default store.
    public var webData: UUID?

    public var isDefault: Bool { id == Self.defaultId }
    public var displayName: String { emoji.map { "\($0) \(name)" } ?? name }

    /// Where this profile syncs inside the folder the user chose: the same places as on Windows and Linux.
    public func syncFolder(chosen: URL) -> URL {
        if isDefault { return chosen }
        let parent = chosen.deletingLastPathComponent()
        if parent.lastPathComponent == "Perfis" && parent.deletingLastPathComponent().lastPathComponent == "DogBrowser" { return chosen }
        let root = chosen.lastPathComponent == "DogBrowser" ? chosen : chosen.appendingPathComponent("DogBrowser")
        var safe = name.replacingOccurrences(of: #"[<>:"/\\|?*\x00-\x1f]"#, with: "_", options: .regularExpression).trimmingCharacters(in: .whitespaces)
        while safe.hasSuffix(".") { safe.removeLast() }
        return root.appendingPathComponent("Perfis").appendingPathComponent(safe.isEmpty ? "Perfil" : safe)
    }
}

/// The list of profiles, in profiles.json. The default one keeps the folder Dog always used; the others
/// live in Profiles/<id> inside it. Every open profile is a process, so each change starts from the file.
public final class ProfileRegistry {
    public enum ProfileError: Error { case isDefault, unknown }

    private let root: URL
    private var file: URL { root.appendingPathComponent("profiles.json") }

    public init(root: URL) { self.root = root }

    /// The default profile first. A broken file must not lock anyone out of it.
    public var all: [Profile] {
        var seen = Set<String>()
        let saved = (try? JSONDecoder().decode([Profile].self, from: Data(contentsOf: file))) ?? []
        // The id is the name of a folder that "Apagar perfil" deletes.
        let valid = saved.filter { Self.isValidId($0.id) && seen.insert($0.id).inserted }
        let main = valid.first(where: \.isDefault) ?? Profile(id: Profile.defaultId, name: "Pessoal")
        return [main] + valid.filter { !$0.isDefault }
    }

    /// By id, or by name when only one profile has it.
    public func find(_ text: String) -> Profile? {
        let profiles = all
        if let match = profiles.first(where: { $0.id == text }) { return match }
        let named = profiles.filter { TextFold.fold($0.name) == TextFold.fold(text) }
        return named.count == 1 ? named[0] : nil
    }

    public func directory(of profile: Profile) -> URL {
        profile.isDefault ? root : root.appendingPathComponent("Profiles").appendingPathComponent(profile.id)
    }

    @discardableResult
    public func create(name: String, emoji: String = "") throws -> Profile {
        let name = Self.clean(name)
        let slug = TextFold.fold(name).replacingOccurrences(of: "[^a-z0-9]+", with: "-", options: .regularExpression)
            .prefix(24).trimmingCharacters(in: CharacterSet(charactersIn: "-"))
        let suffix = UUID().uuidString.prefix(6).lowercased()
        let profile = Profile(id: "\(slug.isEmpty ? "perfil" : slug)-\(suffix)", name: name, emoji: Self.cleanEmoji(emoji), webData: UUID())
        try change { $0.append(profile) }
        return profile
    }

    @discardableResult
    public func rename(_ id: String, name: String, emoji: String = "") throws -> Profile {
        var renamed: Profile?
        try change { profiles in
            guard let i = profiles.firstIndex(where: { $0.id == id }) else { throw ProfileError.unknown }
            profiles[i].name = Self.clean(name)
            profiles[i].emoji = Self.cleanEmoji(emoji)
            renamed = profiles[i]
        }
        return renamed!
    }

    /// Deletes its folder, then its place in the list. The caller makes sure that it is not open.
    public func delete(_ profile: Profile) throws {
        guard !profile.isDefault else { throw ProfileError.isDefault }
        guard Self.isValidId(profile.id) else { throw ProfileError.unknown }
        let folder = directory(of: profile)
        if FileManager.default.fileExists(atPath: folder.path) { try FileManager.default.removeItem(at: folder) }
        try change { $0.removeAll { $0.id == profile.id } }
    }

    static func isValidId(_ id: String) -> Bool {
        id.range(of: "^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$", options: .regularExpression) != nil
    }

    private static func clean(_ name: String) -> String {
        let short = name.split(whereSeparator: \.isWhitespace).joined(separator: " ").prefix(40).trimmingCharacters(in: .whitespaces)
        return short.isEmpty ? "Perfil" : short
    }

    private static func cleanEmoji(_ emoji: String) -> String? {
        let e = emoji.trimmingCharacters(in: .whitespacesAndNewlines)
        return e.isEmpty ? nil : String(e.prefix(2))
    }

    private func change(_ edit: (inout [Profile]) throws -> Void) throws {
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        let lock = FileLock(root.appendingPathComponent("profiles.lock"))
        lock.wait()
        defer { withExtendedLifetime(lock) {} }
        var profiles = all
        try edit(&profiles)
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        try encoder.encode(profiles).write(to: file, options: .atomic)
    }
}

/// A lock between processes, held until this object goes away or the process ends. The file keeps the owner's process id.
public final class FileLock {
    private let fd: Int32

    public init(_ file: URL) { fd = open(file.path, O_RDWR | O_CREAT | O_CLOEXEC, 0o600) }

    deinit { if fd >= 0 { close(fd) } }

    func wait() { _ = flock(fd, LOCK_EX) }

    /// False when another process has it.
    public func tryLock() -> Bool {
        guard flock(fd, LOCK_EX | LOCK_NB) == 0 else { return false }
        ftruncate(fd, 0)
        let pid = Array(String(getpid()).utf8)
        _ = pwrite(fd, pid, pid.count, 0)
        return true
    }

    /// The process that has it, as written by `tryLock`.
    public var owner: pid_t? {
        var buffer = [UInt8](repeating: 0, count: 16)
        let n = pread(fd, &buffer, buffer.count, 0)
        return n > 0 ? pid_t(String(decoding: buffer.prefix(n), as: UTF8.self)) : nil
    }
}
