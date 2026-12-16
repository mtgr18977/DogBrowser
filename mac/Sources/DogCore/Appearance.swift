import Foundation

/// Light, dark, or whatever the system uses.
public enum ThemeMode: String, CaseIterable, Sendable {
    case system, light, dark
}

/// An RGB color, free of any UI framework so the palette is the same as on Windows and testable.
public struct Rgb: Equatable, Sendable {
    public let r: UInt8, g: UInt8, b: UInt8
    public init(_ r: UInt8, _ g: UInt8, _ b: UInt8) { self.r = r; self.g = g; self.b = b }

    public init(hex: String) {
        let h = hex.hasPrefix("#") ? String(hex.dropFirst()) : hex
        let v = UInt32(h, radix: 16) ?? 0
        self.init(UInt8(v >> 16 & 0xFF), UInt8(v >> 8 & 0xFF), UInt8(v & 0xFF))
    }

    public var hex: String { String(format: "#%02X%02X%02X", r, g, b) }

    /// Relative luminance as defined by WCAG 2.x.
    public var luminance: Double {
        func ch(_ c: UInt8) -> Double {
            let s = Double(c) / 255
            return s <= 0.04045 ? s / 12.92 : pow((s + 0.055) / 1.055, 2.4)
        }
        return 0.2126 * ch(r) + 0.7152 * ch(g) + 0.0722 * ch(b)
    }

    /// WCAG contrast ratio, from 1 to 21.
    public static func contrast(_ a: Rgb, _ b: Rgb) -> Double {
        let (hi, lo) = a.luminance >= b.luminance ? (a.luminance, b.luminance) : (b.luminance, a.luminance)
        return (hi + 0.05) / (lo + 0.05)
    }

    /// This color laid over `background` at the given opacity.
    public func over(_ background: Rgb, alpha: Double) -> Rgb {
        func mix(_ a: UInt8, _ b: UInt8) -> UInt8 { UInt8((Double(a) * alpha + Double(b) * (1 - alpha)).rounded()) }
        return Rgb(mix(r, background.r), mix(g, background.g), mix(b, background.b))
    }
}

/// One accent color, with a shade tuned for each theme.
public struct Accent: Equatable, Identifiable, Sendable {
    public let id: String
    public let name: String
    public let light: Rgb
    public let dark: Rgb
    public func color(dark isDark: Bool) -> Rgb { isDark ? dark : light }
}

public enum Accents {
    public static let caramelo = Accent(id: "caramelo", name: "Caramelo", light: Rgb(hex: "#A35A22"), dark: Rgb(hex: "#E7A465"))
    public static let oceano = Accent(id: "oceano", name: "Oceano", light: Rgb(hex: "#2463C7"), dark: Rgb(hex: "#7DAEF5"))
    public static let floresta = Accent(id: "floresta", name: "Floresta", light: Rgb(hex: "#23754F"), dark: Rgb(hex: "#6CCB9C"))
    public static let lavanda = Accent(id: "lavanda", name: "Lavanda", light: Rgb(hex: "#6C4BC0"), dark: Rgb(hex: "#B39AF0"))
    public static let cereja = Accent(id: "cereja", name: "Cereja", light: Rgb(hex: "#B83A52"), dark: Rgb(hex: "#F28AA0"))
    public static let grafite = Accent(id: "grafite", name: "Grafite", light: Rgb(hex: "#4E5563"), dark: Rgb(hex: "#AEB5C2"))

    public static let all = [caramelo, oceano, floresta, lavanda, cereja, grafite]
    public static var `default`: Accent { caramelo }

    public static func find(_ id: String?) -> Accent {
        all.first { $0.id.caseInsensitiveCompare(id ?? "") == .orderedSame } ?? caramelo
    }
}

/// The neutral colors of one theme (same values as Windows). The accent is the only other color.
public struct ThemePalette: Sendable {
    public let isDark: Bool
    public let window, page, text, mutedText, field, divider, hover: Rgb

    public var selectedAlpha: Double { isDark ? 0.17 : 0.11 }
    public func selected(for accent: Accent) -> Rgb { accent.color(dark: isDark).over(window, alpha: selectedAlpha) }

    public static let light = ThemePalette(isDark: false, window: Rgb(hex: "#EFF1F4"), page: Rgb(hex: "#FFFFFF"), text: Rgb(hex: "#1B1B1A"),
                                           mutedText: Rgb(hex: "#62625E"), field: Rgb(hex: "#FFFFFF"), divider: Rgb(hex: "#E2E2DE"), hover: Rgb(hex: "#E6E7EA"))
    public static let dark = ThemePalette(isDark: true, window: Rgb(hex: "#202024"), page: Rgb(hex: "#151517"), text: Rgb(hex: "#EDEDEB"),
                                          mutedText: Rgb(hex: "#A1A19C"), field: Rgb(hex: "#2A2A2E"), divider: Rgb(hex: "#313135"), hover: Rgb(hex: "#2A2A2E"))
    public static func palette(dark: Bool) -> ThemePalette { dark ? .dark : .light }
}

/// The user's appearance choices, stored as "appearance.*" settings like on Windows, so they
/// travel in the sync file and the .conf. "Mica" is a Windows-only effect: kept, but unused here.
public struct AppearanceSettings: Equatable, Sendable {
    public static let themeKey = "appearance.theme"
    public static let accentKey = "appearance.accent"
    public static let micaKey = "appearance.mica"
    public static let pagesKey = "appearance.pages-follow-theme"

    public var theme: ThemeMode = .system
    public var accentId: String = "caramelo"
    public var mica: Bool = true
    public var pagesFollowTheme: Bool = true

    public init(theme: ThemeMode = .system, accentId: String = "caramelo", mica: Bool = true, pagesFollowTheme: Bool = true) {
        self.theme = theme; self.accentId = accentId; self.mica = mica; self.pagesFollowTheme = pagesFollowTheme
    }

    public var accent: Accent { Accents.find(accentId) }

    public func isDark(systemIsDark: Bool) -> Bool {
        switch theme {
        case .dark: return true
        case .light: return false
        case .system: return systemIsDark
        }
    }

    public static func load(_ get: (String) -> String?) -> AppearanceSettings {
        AppearanceSettings(
            theme: get(themeKey).flatMap { ThemeMode(rawValue: $0.lowercased()) } ?? .system,
            accentId: Accents.find(get(accentKey)).id,
            mica: parseBool(get(micaKey), true),
            pagesFollowTheme: parseBool(get(pagesKey), true))
    }

    public func save(_ set: (String, String) -> Void) {
        set(Self.themeKey, theme.rawValue)
        set(Self.accentKey, accent.id)
        set(Self.micaKey, mica ? "true" : "false")
        set(Self.pagesKey, pagesFollowTheme ? "true" : "false")
    }

    static func parseBool(_ v: String?, _ fallback: Bool) -> Bool {
        switch v?.lowercased() {
        case "true": return true
        case "false": return false
        default: return fallback
        }
    }
}
