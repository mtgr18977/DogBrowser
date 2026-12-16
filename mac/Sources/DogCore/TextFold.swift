import Foundation

public enum TextFold {
    /// Lower case, no accents, single spaces ("Médico  Já" -> "medico ja"). Same as the Windows TrailSearch.Fold.
    public static func fold(_ text: String?) -> String {
        guard let text, !text.isEmpty else { return "" }
        var out = ""
        var lastSpace = true
        for scalar in text.decomposedStringWithCanonicalMapping.unicodeScalars {
            if scalar.properties.generalCategory == .nonspacingMark { continue }
            if scalar.properties.isWhitespace {
                if !lastSpace { out.append(" ") }
                lastSpace = true
                continue
            }
            out.append(String(scalar).lowercased())
            lastSpace = false
        }
        while out.hasSuffix(" ") { out.removeLast() }
        return out
    }
}
