import Foundation

public enum ReaderTheme: String, CaseIterable, Sendable { case auto, light, sepia, dark }
public enum ReaderFont: String, CaseIterable, Sendable { case serif, sans }

/// How wide the text column is.
public enum ReaderWidth: String, CaseIterable, Sendable {
    case narrow, medium, wide

    /// Longest line, in "ch" (about the width of one character).
    var lineCh: Int {
        switch self {
        case .narrow: return 56
        case .medium: return 68
        case .wide: return 84
        }
    }
}

/// The colors of the reading page, the same as on Windows.
struct ReaderColors {
    let isDark: Bool
    let background, text, muted, link, divider, surface: Rgb

    static func of(_ theme: ReaderTheme, appIsDark: Bool, accent: Accent) -> ReaderColors {
        let hex: (bg: String, text: String, muted: String, divider: String, surface: String)
        let dark = theme == .dark || (theme == .auto && appIsDark)
        if dark {
            hex = ("#151517", "#E4E4E1", "#A1A19C", "#313135", "#202024")
        } else if theme == .sepia {
            hex = ("#F5EDDC", "#3A2E22", "#6B5A45", "#E2D6BE", "#EDE2CB")
        } else {
            hex = ("#FFFFFF", "#1B1B1A", "#62625E", "#E2E2DE", "#F4F4F2")
        }
        let bg = Rgb(hex: hex.bg)
        return ReaderColors(isDark: dark, background: bg, text: Rgb(hex: hex.text), muted: Rgb(hex: hex.muted),
                            link: readable(accent.color(dark: dark), on: bg, dark: dark), divider: Rgb(hex: hex.divider), surface: Rgb(hex: hex.surface))
    }

    /// Moves the accent toward black (light page) or white (dark page) until it reads on the background.
    private static func readable(_ color: Rgb, on background: Rgb, dark: Bool) -> Rgb {
        let target = dark ? Rgb(255, 255, 255) : Rgb(0, 0, 0)
        var c = color
        var alpha = 0.05
        while Rgb.contrast(c, background) < 4.5 && alpha <= 1 {
            c = target.over(color, alpha: alpha)
            alpha += 0.05
        }
        return c
    }

    var json: [String: Any] {
        ["dark": isDark, "bg": background.hex, "text": text.hex, "muted": muted.hex, "link": link.hex, "divider": divider.hex, "surface": surface.hex]
    }
}

/// The reading-mode choices, stored as "reader.*" settings like on Windows, so they travel in the
/// sync file and the .conf.
public struct ReaderSettings: Equatable, Sendable {
    public static let keyPrefix = "reader."
    public static let sizes = 14...32

    public var theme = ReaderTheme.auto
    public var font = ReaderFont.serif
    public var size = 20
    public var width = ReaderWidth.medium

    public init() {}

    /// Reads the choices by name ("theme", "font", "size", "width"): from the settings, or from what the reading page sends back.
    public init(_ get: (String) -> String?) {
        theme = get("theme").flatMap { ReaderTheme(rawValue: $0.lowercased()) } ?? theme
        font = get("font").flatMap { ReaderFont(rawValue: $0.lowercased()) } ?? font
        size = min(max(get("size").flatMap { Int($0) } ?? size, Self.sizes.lowerBound), Self.sizes.upperBound)
        width = get("width").flatMap { ReaderWidth(rawValue: $0.lowercased()) } ?? width
    }

    public static func load(_ getSetting: (String) -> String?) -> ReaderSettings { ReaderSettings { getSetting(keyPrefix + $0) } }

    public func save(_ set: (String, String) -> Void) {
        set(Self.keyPrefix + "theme", theme.rawValue)
        set(Self.keyPrefix + "font", font.rawValue)
        set(Self.keyPrefix + "size", String(size))
        set(Self.keyPrefix + "width", width.rawValue)
    }

    /// What reader.js expects (src/DogBrowser.App/Browser/Reader), as JSON.
    public func config(appIsDark: Bool, accent: Accent) -> String {
        let colors = ReaderTheme.allCases.map { ($0.rawValue, ReaderColors.of($0, appIsDark: appIsDark, accent: accent).json) }
        let config: [String: Any] = [
            "prefs": ["theme": theme.rawValue, "font": font.rawValue, "size": size, "width": width.rawValue] as [String: Any],
            "colors": Dictionary(uniqueKeysWithValues: colors),
            "lineCh": Dictionary(uniqueKeysWithValues: ReaderWidth.allCases.map { ($0.rawValue, $0.lineCh) }),
            "minSize": Self.sizes.lowerBound,
            "maxSize": Self.sizes.upperBound,
        ]
        return String(decoding: try! JSONSerialization.data(withJSONObject: config, options: [.sortedKeys]), as: UTF8.self)
    }
}
