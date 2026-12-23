import Foundation

/// What a .conf file holds: settings (by their internal key) and per-site rules.
public struct DogConfigData {
    public var settings: [String: String]
    public var sites: [SiteRule]
    public var warnings: [String]
}

/// The readable settings file ("dog.conf"), identical to the Windows one: Portuguese, INI-like,
/// one setting per line. A file written on Windows opens here and the other way around.
public enum DogConfig {
    public static let fileExtension = "conf"

    enum Kind { case bool, text, int, choice }

    struct Entry {
        let section, key, settingKey: String
        let kind: Kind
        let comment: String
        var choices: [(conf: String, setting: String)] = []
        var min = 0, max = 0
    }

    static let entries: [Entry] = [
        Entry(section: "aparencia", key: "tema", settingKey: "appearance.theme", kind: .choice, comment: "sistema, claro ou escuro",
              choices: [("sistema", "system"), ("claro", "light"), ("escuro", "dark")]),
        Entry(section: "aparencia", key: "destaque", settingKey: "appearance.accent", kind: .choice, comment: "caramelo, oceano, floresta, lavanda, cereja ou grafite",
              choices: [("caramelo", "caramelo"), ("oceano", "oceano"), ("floresta", "floresta"), ("lavanda", "lavanda"), ("cereja", "cereja"), ("grafite", "grafite")]),
        Entry(section: "aparencia", key: "mica", settingKey: "appearance.mica", kind: .bool, comment: "fundo translúcido do Windows 11"),
        Entry(section: "aparencia", key: "sites_seguem_tema", settingKey: "appearance.pages-follow-theme", kind: .bool, comment: "pede aos sites o mesmo tema claro/escuro"),
        Entry(section: "leitura", key: "tema", settingKey: "reader.theme", kind: .choice, comment: "modo de leitura: automatico (segue o tema), claro, sepia ou escuro",
              choices: [("automatico", "auto"), ("claro", "light"), ("sepia", "sepia"), ("escuro", "dark")]),
        Entry(section: "leitura", key: "fonte", settingKey: "reader.font", kind: .choice, comment: "serifa ou sem_serifa",
              choices: [("serifa", "serif"), ("sem_serifa", "sans")]),
        Entry(section: "leitura", key: "tamanho", settingKey: "reader.size", kind: .int, comment: "tamanho do texto em pixels, de 14 a 32", min: 14, max: 32),
        Entry(section: "leitura", key: "largura", settingKey: "reader.width", kind: .choice, comment: "largura da coluna: estreita, media ou larga",
              choices: [("estreita", "narrow"), ("media", "medium"), ("larga", "wide")]),
        Entry(section: "barra_lateral", key: "largura", settingKey: "layout.sidebarWidth", kind: .int, comment: "em pixels, de 200 a 640", min: 200, max: 640),
        Entry(section: "bloqueador", key: "ligado", settingKey: "adblock.enabled", kind: .bool, comment: "bloqueador de anúncios"),
        Entry(section: "busca", key: "modelo", settingKey: "search.template", kind: .text, comment: "endereço de busca; {0} é o que você digitou"),
        Entry(section: "atualizacoes", key: "procurar_ao_abrir", settingKey: "update.auto", kind: .bool, comment: "procura versão nova uma vez por dia"),
    ]

    /// The settings a .conf covers.
    public static var settingKeys: Set<String> { Set(entries.map(\.settingKey)) }

    public static func export(getSetting: (String) -> String?, userRules: [SiteRule], profileName: String? = nil) -> String {
        var out = "# Dog Browser: configurações\n"
        if let profileName, !profileName.isEmpty { out += "# Perfil: \(profileName)\n" }
        out += "# Edite à vontade: sim/não, uma configuração por linha. Linhas com # são comentários.\n"
        out += "# Não guarda senhas, cookies nem páginas.\n"
        var sections: [String] = []
        for e in entries where !sections.contains(e.section) { sections.append(e.section) }
        for section in sections {
            var lines: [String] = []
            for e in entries where e.section == section {
                guard let raw = getSetting(e.settingKey), let value = toConf(e, raw) else { continue }
                lines.append("# \(e.comment)")
                lines.append("\(e.key) = \(value)")
            }
            if lines.isEmpty { continue }
            out += "\n[\(section)]\n" + lines.joined(separator: "\n") + "\n"
        }
        let rules = userRules.sorted { $0.domain.lowercased() < $1.domain.lowercased() }
        if !rules.isEmpty {
            out += "\n[sites]\n# domínio = links_no_lugar, bloqueador_pausado, popups_como_pagina ou popups_sempre (ou: padrao)\n"
            for r in rules { out += "\(r.domain) = \(siteFlags(r))\n" }
        }
        return out
    }

    public static func parse(_ text: String) -> DogConfigData {
        var settings: [String: String] = [:]
        var sites: [SiteRule] = []
        var warnings: [String] = []
        var section = ""
        var lineNo = 0
        for raw in text.replacingOccurrences(of: "\r\n", with: "\n").split(separator: "\n", omittingEmptySubsequences: false) {
            lineNo += 1
            let line = raw.trimmingCharacters(in: .whitespaces)
            if line.isEmpty || line.hasPrefix("#") || line.hasPrefix(";") { continue }
            if line.hasPrefix("[") && line.hasSuffix("]") {
                section = normalize(String(line.dropFirst().dropLast()))
                continue
            }
            guard let eq = line.firstIndex(of: "="), eq != line.startIndex else {
                warnings.append("Linha \(lineNo): sem \"=\", ignorada.")
                continue
            }
            let key = line[..<eq].trimmingCharacters(in: .whitespaces)
            let value = line[line.index(after: eq)...].trimmingCharacters(in: .whitespaces)
            if section == "sites" {
                if let rule = parseSite(key, value) { sites.append(rule) } else { warnings.append("Linha \(lineNo): regra de site \"\(value)\" não reconhecida.") }
                continue
            }
            guard let entry = entries.first(where: { $0.section == section && $0.key == normalize(key) }) else {
                warnings.append("Linha \(lineNo): \"\(key)\" em [\(section)] não existe nesta versão, ignorada.")
                continue
            }
            if let setting = toSetting(entry, value) { settings[entry.settingKey] = setting }
            else { warnings.append("Linha \(lineNo): valor \"\(value)\" não serve para \(key) (\(entry.comment)).") }
        }
        return DogConfigData(settings: settings, sites: sites, warnings: warnings)
    }

    static func toConf(_ e: Entry, _ raw: String) -> String? {
        switch e.kind {
        case .bool:
            switch raw.lowercased() { case "true": return "sim"; case "false": return "não"; default: return nil }
        case .choice: return e.choices.first { $0.setting.caseInsensitiveCompare(raw) == .orderedSame }?.conf
        case .int: return Int(raw).map(String.init)
        case .text: return raw
        }
    }

    static func toSetting(_ e: Entry, _ value: String) -> String? {
        switch e.kind {
        case .bool:
            switch normalize(value) {
            case "sim", "s", "true", "1", "ligado", "yes": return "true"
            case "nao", "n", "false", "0", "desligado", "no": return "false"
            default: return nil
            }
        case .choice:
            let v = normalize(value)
            return e.choices.first { $0.conf == v || $0.setting == v }?.setting
        case .int:
            guard let i = Int(value) else { return nil }
            return String(Swift.min(Swift.max(i, e.min), e.max))
        case .text:
            return value.isEmpty ? nil : value
        }
    }

    static func siteFlags(_ r: SiteRule) -> String {
        var flags: [String] = []
        if r.linksInPlace { flags.append("links_no_lugar") }
        if r.adblockPaused { flags.append("bloqueador_pausado") }
        if r.popupPolicy == .alwaysPage { flags.append("popups_como_pagina") }
        if r.popupPolicy == .alwaysPopup { flags.append("popups_sempre") }
        return flags.isEmpty ? "padrao" : flags.joined(separator: ", ")
    }

    static func parseSite(_ domain0: String, _ value: String) -> SiteRule? {
        let domain = domain0.trimmingCharacters(in: .whitespaces).lowercased()
        guard !domain.isEmpty, !domain.contains(" "), !domain.contains("/") else { return nil }
        var rule = SiteRule(domain: domain)
        for flag in value.split(separator: ",").map({ normalize($0.trimmingCharacters(in: .whitespaces)) }) where !flag.isEmpty {
            switch flag {
            case "links_no_lugar": rule.linksInPlace = true
            case "bloqueador_pausado": rule.adblockPaused = true
            case "popups_como_pagina": rule.popupPolicy = .alwaysPage
            case "popups_sempre": rule.popupPolicy = .alwaysPopup
            case "padrao": break
            default: return nil
            }
        }
        return rule
    }

    /// Lower case, no accents, spaces and hyphens as underscores ("Barra lateral" = "barra_lateral").
    static func normalize(_ s: String) -> String {
        TextFold.fold(s).replacingOccurrences(of: " ", with: "_").replacingOccurrences(of: "-", with: "_")
    }
}
