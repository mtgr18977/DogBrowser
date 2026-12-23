import XCTest
@testable import DogCore

final class ReaderSettingsTests: XCTestCase {
    func testLoadsSavesAndClamps() {
        XCTAssertEqual(ReaderSettings.load { _ in nil }, ReaderSettings())
        var stored = ["reader.theme": "Sepia", "reader.font": "sans", "reader.size": "99", "reader.width": "gigante"]
        let s = ReaderSettings.load { stored[$0] }
        XCTAssertEqual(s.theme, .sepia)
        XCTAssertEqual(s.font, .sans)
        XCTAssertEqual(s.size, 32)
        XCTAssertEqual(s.width, .medium)
        s.save { stored[$0] = $1 }
        XCTAssertEqual(stored, ["reader.theme": "sepia", "reader.font": "sans", "reader.size": "32", "reader.width": "medium"])
        XCTAssertTrue(stored.keys.allSatisfy(FolderSync.isSyncedSetting))
        XCTAssertTrue(DogConfig.export(getSetting: { stored[$0] }, userRules: []).contains("[leitura]\n# modo de leitura"))
        XCTAssertEqual(DogConfig.parse("[leitura]\nfonte = sem serifa\nlargura = média").settings, ["reader.font": "sans", "reader.width": "medium"])
    }

    func testConfigHasWhatReaderJsReads() throws {
        let json = try XCTUnwrap(JSONSerialization.jsonObject(with: Data(ReaderSettings().config(appIsDark: true, accent: Accents.oceano).utf8)) as? [String: Any])
        let colors = try XCTUnwrap(json["colors"] as? [String: [String: Any]])
        XCTAssertEqual(Set(colors.keys), ["auto", "light", "sepia", "dark"])
        XCTAssertEqual(colors["auto"]?["bg"] as? String, "#151517", "auto follows the app's theme")
        XCTAssertEqual(json["lineCh"] as? [String: Int], ["narrow": 56, "medium": 68, "wide": 84])
        XCTAssertEqual((json["prefs"] as? [String: Any])?["size"] as? Int, 20)
    }

    func testColorsAreReadable() {
        for theme in ReaderTheme.allCases {
            for accent in Accents.all {
                let c = ReaderColors.of(theme, appIsDark: true, accent: accent)
                XCTAssertGreaterThanOrEqual(Rgb.contrast(c.text, c.background), 7, "\(theme)")
                XCTAssertGreaterThanOrEqual(Rgb.contrast(c.muted, c.background), 4.5, "\(theme)")
                XCTAssertGreaterThanOrEqual(Rgb.contrast(c.link, c.background), 4.5, "\(theme) \(accent.name)")
            }
        }
    }
}
