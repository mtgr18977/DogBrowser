import AppKit
import DogCore
import SwiftUI

extension Rgb {
    var color: Color { Color(red: Double(r) / 255, green: Double(g) / 255, blue: Double(b) / 255) }
}

extension AppearanceSettings {
    var colorScheme: ColorScheme? {
        switch theme {
        case .system: return nil
        case .light: return .light
        case .dark: return .dark
        }
    }
}

/// The current palette and accent for a view, from the app's settings and the effective color scheme.
struct DogTheme {
    let palette: ThemePalette
    let accent: Accent

    init(_ a: AppearanceSettings, scheme: ColorScheme) {
        palette = .palette(dark: scheme == .dark)
        accent = a.accent
    }

    var accentColor: Color { accent.color(dark: palette.isDark).color }
    var selected: Color { palette.selected(for: accent).color }
    var hover: Color { palette.hover.color.opacity(0.8) }
    var muted: Color { palette.mutedText.color }
}
