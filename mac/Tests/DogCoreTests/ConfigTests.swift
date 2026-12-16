import XCTest
@testable import DogCore

final class ConfigTests: XCTestCase {
    /// A file as the Windows version exports it.
    static let windowsConf = """
    # Dog Browser: configurações
    # Perfil: Trabalho

    [aparencia]
    # sistema, claro ou escuro
    tema = escuro
    destaque = floresta
    mica = não
    sites_seguem_tema = sim

    [Barra lateral]
    largura = 900

    [bloqueador]
    ligado = sim

    [busca]
    modelo = https://www.google.com/search?q={0}

    [sites]
    mail.example.com = links_no_lugar, bloqueador_pausado
    pagamento.example = popups_sempre
    estranho.example = voar
    """

    func testReadsTheWindowsFile() {
        let c = DogConfig.parse(Self.windowsConf)
        XCTAssertEqual(c.settings["appearance.theme"], "dark")
        XCTAssertEqual(c.settings["appearance.accent"], "floresta")
        XCTAssertEqual(c.settings["appearance.mica"], "false")
        XCTAssertEqual(c.settings["layout.sidebarWidth"], "640")
        XCTAssertEqual(c.settings["search.template"], "https://www.google.com/search?q={0}")
        XCTAssertEqual(c.sites.count, 2)
        XCTAssertEqual(c.sites.first?.adblockPaused, true)
        XCTAssertEqual(c.sites.last?.popupPolicy, .alwaysPopup)
        XCTAssertEqual(c.warnings.count, 1)
    }

    func testExportRoundTrips() {
        let settings = ["appearance.theme": "light", "appearance.accent": "cereja", "adblock.enabled": "false", "sync.folder": "/x"]
        let text = DogConfig.export(getSetting: { settings[$0] }, userRules: [SiteRule(domain: "a.com", linksInPlace: true)], profileName: "Mac")
        XCTAssertTrue(text.contains("tema = claro"))
        XCTAssertTrue(text.contains("ligado = não"))
        XCTAssertFalse(text.contains("/x"))
        let back = DogConfig.parse(text)
        XCTAssertEqual(back.settings, ["appearance.theme": "light", "appearance.accent": "cereja", "adblock.enabled": "false"])
        XCTAssertEqual(back.sites, [SiteRule(domain: "a.com", linksInPlace: true)])
        XCTAssertTrue(back.warnings.isEmpty)
    }

    func testAppearanceDefaultsAndContrast() {
        let a = AppearanceSettings.load { _ in nil }
        XCTAssertEqual(a, AppearanceSettings())
        XCTAssertEqual(AppearanceSettings.load { $0 == AppearanceSettings.accentKey ? "OCEANO" : nil }.accentId, "oceano")
        for accent in Accents.all {
            XCTAssertGreaterThanOrEqual(Rgb.contrast(accent.light, ThemePalette.light.page), 4.5, accent.name)
            XCTAssertGreaterThanOrEqual(Rgb.contrast(accent.dark, ThemePalette.dark.page), 4.5, accent.name)
        }
    }
}
