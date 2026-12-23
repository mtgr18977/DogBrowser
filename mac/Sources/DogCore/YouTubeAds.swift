import Foundation

/// The script that takes the ads out of YouTube videos on the Mac. WebKit blocks requests by itself
/// but cannot run the lists' scriptlets, so adblock-rust (native/dogblock, the library of the other
/// systems) picks the ones uBlock Origin's lists use on YouTube, and they run as a user script.
public enum YouTubeAds {
    static let hosts = ["www.youtube.com", "m.youtube.com", "music.youtube.com", "tv.youtube.com",
                        "www.youtube-nocookie.com", "www.youtubekids.com"]

    /// `scriptlets` is scriptlets.json; `lists` are uBlock Origin's, the only ones trusted to use all of them.
    /// Nil when nothing in the lists applies to YouTube, which means that they did not download whole.
    public static func script(library: URL, scriptlets: String, lists: [String]) throws -> String? {
        let engine = try ScriptletEngine(library: library, scriptlets: scriptlets, lists: lists)
        var cases = ""
        for host in hosts {
            let code = engine.script(for: "https://\(host)/")
            if !code.isEmpty { cases += "case '\(host)': (() => { try {\n\(code)\n} catch (e) {} })(); break;\n" }
        }
        return cases.isEmpty ? nil : "switch (location.hostname) {\n\(cases)}"
    }
}

/// adblock-rust, loaded from the library that ships in the app.
final class ScriptletEngine {
    struct LoadError: LocalizedError {
        let errorDescription: String?
    }

    private typealias New = @convention(c) (UnsafePointer<CChar>?, UnsafePointer<CChar>?) -> OpaquePointer?
    private typealias UseResources = @convention(c) (OpaquePointer?, UnsafePointer<CChar>?) -> Bool
    private typealias Cosmetic = @convention(c) (OpaquePointer?, UnsafePointer<CChar>?) -> UnsafeMutablePointer<CChar>?
    private typealias FreeString = @convention(c) (UnsafeMutablePointer<CChar>?) -> Void
    private typealias FreeEngine = @convention(c) (OpaquePointer?) -> Void

    private let engine: OpaquePointer
    private let cosmetic: Cosmetic
    private let freeString: FreeString
    private let freeEngine: FreeEngine

    init(library: URL, scriptlets: String, lists: [String]) throws {
        // Never closed: Rust libraries do not support being unloaded.
        guard let handle = dlopen(library.path, RTLD_NOW | RTLD_LOCAL) else { throw LoadError(errorDescription: String(cString: dlerror())) }
        func function<T>(_ name: String, _ type: T.Type) throws -> T {
            guard let symbol = dlsym(handle, name) else { throw LoadError(errorDescription: "\(name) não existe em \(library.lastPathComponent)") }
            return unsafeBitCast(symbol, to: type)
        }
        cosmetic = try function("dog_engine_url_cosmetic_resources", Cosmetic.self)
        freeString = try function("dog_string_free", FreeString.self)
        freeEngine = try function("dog_engine_free", FreeEngine.self)
        let new = try function("dog_engine_new", New.self)
        let useResources = try function("dog_engine_use_resources_json", UseResources.self)
        guard let engine = new("", lists.joined(separator: "\n").replacingOccurrences(of: "\0", with: "")) else {
            throw LoadError(errorDescription: "o motor não aceitou as listas")
        }
        self.engine = engine
        guard useResources(engine, scriptlets) else { throw LoadError(errorDescription: "scriptlets.json não é válido") }
    }

    deinit { freeEngine(engine) }

    func script(for url: String) -> String {
        struct Resources: Decodable { let injected_script: String }
        guard let text = cosmetic(engine, url) else { return "" }
        defer { freeString(text) }
        return (try? JSONDecoder().decode(Resources.self, from: Data(String(cString: text).utf8)))?.injected_script ?? ""
    }
}
