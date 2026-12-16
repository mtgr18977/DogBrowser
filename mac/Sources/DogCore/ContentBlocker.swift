import Foundation

/// Converts Adblock Plus / uBlock Origin filter lists (EasyList, EasyPrivacy...) into WebKit
/// content-blocker rules (the JSON that WKContentRuleListStore compiles). This replaces the
/// Windows adblock-rust engine: WebKit then blocks requests and hides elements by itself,
/// without any code running per request.
///
/// What converts: network rules (||domain^, |anchors, *, ^, $third-party, $domain=, resource types,
/// $match-case), @@ exceptions (including $document), and element hiding (##, domain##, #@#).
/// What is skipped (WebKit cannot express it): regex rules, $redirect, $csp, $removeparam,
/// scriptlets (##+js), procedural cosmetics (:has-text, :xpath...), HTML filters.
public enum ContentBlockerConverter {
    /// WebKit refuses lists larger than this.
    public static let maxRules = 150_000
    /// Generic hiding selectors grouped per rule (WebKit joins them with ", ").
    static let selectorsPerRule = 250

    public struct Result {
        public var json: String
        public var ruleCount: Int
        public var networkRules: Int
        public var cosmeticRules: Int
        public var exceptionRules: Int
        public var skipped: Int
    }

    public static func convert(lists: [String]) -> Result {
        var blocks: [[String: Any]] = []
        var exceptions: [[String: Any]] = []
        var documentExceptions: [[String: Any]] = []
        var genericSelectors: [String] = []
        var specific: [(selector: String, ifDomains: [String], unlessDomains: [String])] = []
        var hideExceptions: [String: [String]] = [:] // selector -> domains where it must not apply
        var seenGeneric = Set<String>()
        var skipped = 0

        for list in lists {
            for raw in list.split(whereSeparator: \.isNewline) {
                let line = raw.trimmingCharacters(in: .whitespaces)
                if line.isEmpty || line.hasPrefix("!") || line.hasPrefix("[") { continue }
                if let cosmetic = parseCosmetic(line) {
                    switch cosmetic {
                    case .skip:
                        skipped += 1
                    case let .hide(selector, ifDomains, unlessDomains):
                        if ifDomains.isEmpty && unlessDomains.isEmpty {
                            if seenGeneric.insert(selector).inserted { genericSelectors.append(selector) }
                        } else {
                            specific.append((selector, ifDomains, unlessDomains))
                        }
                    case let .unhide(selector, domains):
                        hideExceptions[selector, default: []].append(contentsOf: domains)
                    }
                    continue
                }
                guard let rule = parseNetwork(line) else { skipped += 1; continue }
                if rule.isDocumentException {
                    documentExceptions.append(rule.json)
                } else if rule.isException {
                    exceptions.append(rule.json)
                } else {
                    blocks.append(rule.json)
                }
            }
        }

        var cosmetic: [[String: Any]] = []
        // Generic selectors: grouped, except those with #@# exceptions, which need unless-domain.
        var grouped: [String] = []
        for s in genericSelectors {
            if let except = hideExceptions[s], !except.isEmpty {
                cosmetic.append(hideRule([s], ifDomains: [], unlessDomains: except))
            } else {
                grouped.append(s)
            }
        }
        var i = 0
        while i < grouped.count {
            cosmetic.append(hideRule(Array(grouped[i..<min(i + selectorsPerRule, grouped.count)]), ifDomains: [], unlessDomains: []))
            i += selectorsPerRule
        }
        for s in specific {
            let except = Set(hideExceptions[s.selector] ?? [])
            if !s.ifDomains.isEmpty {
                let domains = s.ifDomains.filter { !except.contains($0) }
                if domains.isEmpty { continue }
                cosmetic.append(hideRule([s.selector], ifDomains: domains, unlessDomains: []))
            } else {
                cosmetic.append(hideRule([s.selector], ifDomains: [], unlessDomains: s.unlessDomains + except))
            }
        }

        // Order matters: ignore-previous-rules only cancels the rules before it.
        var all = blocks + cosmetic + exceptions + documentExceptions
        if all.count > maxRules {
            // Keep every exception; drop cosmetic rules from the end first, then network rules.
            let keepTail = exceptions.count + documentExceptions.count
            let room = maxRules - keepTail
            all = Array((blocks + cosmetic).prefix(room)) + exceptions + documentExceptions
        }
        let data = (try? JSONSerialization.data(withJSONObject: all, options: [.sortedKeys, .withoutEscapingSlashes])) ?? Data("[]".utf8)
        return Result(json: String(decoding: data, as: UTF8.self), ruleCount: all.count, networkRules: blocks.count,
                      cosmeticRules: cosmetic.count, exceptionRules: exceptions.count + documentExceptions.count, skipped: skipped)
    }

    // MARK: element hiding

    enum Cosmetic {
        case hide(selector: String, ifDomains: [String], unlessDomains: [String])
        case unhide(selector: String, domains: [String])
        case skip
    }

    /// Selectors WebKit's content blocker cannot parse, or that need a script (uBO extensions).
    static let unsupportedSelectorParts = [
        ":-abp-", ":has-text(", ":xpath(", ":upward(", ":remove(", ":style(", ":matches-css", ":min-text-length(",
        ":watch-attr(", ":others(", ":if(", ":if-not(", ":nth-ancestor(", ":matches-path(", ":matches-attr(",
        ":matches-media(", ":matches-prop(", ":remove-attr(", ":remove-class(", ":contains(", ":has(", ":not(:has(",
        ":shadow", ":-ext-", ":spath(", ":xpath", "{", "}",
    ]

    static func parseCosmetic(_ line: String) -> Cosmetic? {
        // Order matters: the longer separators contain "##".
        let separators = ["#@$#", "#@%#", "#@?#", "#$?#", "#@#", "#?#", "#$#", "#%#", "##"]
        for sep in separators {
            guard let r = line.range(of: sep) else { continue }
            let domainsPart = String(line[..<r.lowerBound])
            let selector = String(line[r.upperBound...]).trimmingCharacters(in: .whitespaces)
            // Anything but plain hiding (scriptlets, procedural, CSS injection, HTML filters) is skipped.
            guard sep == "##" || sep == "#@#" else { return .skip }
            if selector.isEmpty || selector.hasPrefix("+js(") || selector.hasPrefix("^") || !selector.allSatisfy(\.isASCII) { return .skip }
            if unsupportedSelectorParts.contains(where: { selector.contains($0) }) { return .skip }
            if domainsPart.contains("/") || domainsPart.contains("*") { return .skip } // regex or wildcard domains
            var ifDomains: [String] = []
            var unless: [String] = []
            for d in domainsPart.split(separator: ",").map({ $0.trimmingCharacters(in: .whitespaces).lowercased() }) where !d.isEmpty {
                if d.hasPrefix("~") {
                    if let dom = cleanDomain(String(d.dropFirst())) { unless.append(dom) }
                } else if let dom = cleanDomain(d) {
                    ifDomains.append(dom)
                } else {
                    return .skip
                }
            }
            if sep == "#@#" {
                return ifDomains.isEmpty ? .skip : .unhide(selector: selector, domains: ifDomains) // generic unhide: no way to express
            }
            if !ifDomains.isEmpty { unless = [] } // WebKit cannot mix if-domain and unless-domain
            return .hide(selector: selector, ifDomains: ifDomains, unlessDomains: unless)
        }
        return nil
    }

    static func hideRule(_ selectors: [String], ifDomains: [String], unlessDomains: [String]) -> [String: Any] {
        var trigger: [String: Any] = ["url-filter": ".*"]
        if !ifDomains.isEmpty { trigger["if-domain"] = ifDomains.map { "*" + $0 } }
        if !unlessDomains.isEmpty { trigger["unless-domain"] = unlessDomains.map { "*" + $0 } }
        return ["trigger": trigger, "action": ["type": "css-display-none", "selector": selectors.joined(separator: ", ")]]
    }

    /// Lowercase ASCII domain, or nil (entities like "google.*" and non-ASCII names are not supported).
    static func cleanDomain(_ d: String) -> String? {
        let d = d.lowercased()
        guard !d.isEmpty, d.allSatisfy({ $0.isASCII && ($0.isLetter || $0.isNumber || $0 == "." || $0 == "-" || $0 == "_") }),
              !d.hasSuffix("."), !d.hasPrefix(".") else { return nil }
        return d
    }

    // MARK: network rules

    struct NetworkRule {
        var json: [String: Any]
        var isException: Bool
        var isDocumentException: Bool
    }

    /// Resource types WebKit knows, and the filter options that map to them.
    static let typeMap: [String: [String]] = [
        "script": ["script"], "image": ["image"], "stylesheet": ["style-sheet"], "css": ["style-sheet"],
        "font": ["font"], "media": ["media"], "xmlhttprequest": ["raw"], "xhr": ["raw"], "websocket": ["raw"],
        "other": ["raw"], "object": ["raw"], "ping": ["ping"], "beacon": ["ping"], "popup": ["popup"],
        "subdocument": ["document"], "frame": ["document"],
    ]
    static let allTypes = ["script", "image", "style-sheet", "font", "media", "raw", "ping", "document", "svg-document", "popup"]

    static func parseNetwork(_ line0: String) -> NetworkRule? {
        var line = line0
        var isException = false
        if line.hasPrefix("@@") {
            isException = true
            line.removeFirst(2)
        }
        // Split "pattern$options"; a regex rule (/.../) is not supported.
        var pattern = line
        var options: [String] = []
        if line.hasPrefix("/") && (line.hasSuffix("/") || line.contains("/$")) { return nil } // regex rule
        if let dollar = line.lastIndex(of: "$") {
            pattern = String(line[..<dollar])
            options = line[line.index(after: dollar)...].split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces).lowercased() }
        }
        if pattern.hasPrefix("/") && pattern.hasSuffix("/") && pattern.count > 2 { return nil }
        if !pattern.allSatisfy(\.isASCII) { return nil }

        var types: [String] = []
        var negTypes: [String] = []
        var loadType: String?
        var ifDomains: [String] = []
        var unlessDomains: [String] = []
        var caseSensitive = false
        var isDocument = false
        var childFrameOnly = false

        for opt in options where !opt.isEmpty {
            let neg = opt.hasPrefix("~")
            let name = neg ? String(opt.dropFirst()) : opt
            switch name {
            case "third-party", "3p":
                loadType = neg ? "first-party" : "third-party"
            case "first-party", "1p":
                loadType = neg ? "third-party" : "first-party"
            case "match-case":
                caseSensitive = true
            case "important", "all":
                break
            case "document", "doc":
                if neg { return nil }
                isDocument = true
            case "subdocument", "frame":
                if neg { negTypes.append("document") } else { types.append("document"); childFrameOnly = true }
            default:
                if name.hasPrefix("domain=") || name.hasPrefix("from=") {
                    for d in name.split(separator: "=", maxSplits: 1)[1].split(separator: "|") {
                        let s = String(d)
                        if s.hasPrefix("~") {
                            if let c = cleanDomain(String(s.dropFirst())) { unlessDomains.append(c) } else { return nil }
                        } else if let c = cleanDomain(s) { ifDomains.append(c) } else { return nil }
                    }
                } else if let mapped = typeMap[name] {
                    if neg { negTypes += mapped } else { types += mapped }
                } else {
                    return nil // $redirect, $csp, $removeparam, $badfilter, $generichide... WebKit cannot do these
                }
            }
        }
        if !ifDomains.isEmpty && !unlessDomains.isEmpty { unlessDomains = [] }

        if isDocument {
            // "@@||site^$document" turns the blocker off on that site: ignore every rule on its pages.
            guard isException, let host = documentHost(pattern) else { return nil }
            return NetworkRule(json: ["trigger": ["url-filter": ".*", "if-domain": ["*" + host]], "action": ["type": "ignore-previous-rules"]],
                               isException: true, isDocumentException: true)
        }

        guard let filter = urlFilter(pattern) else { return nil }
        if filter == ".*" && ifDomains.isEmpty && unlessDomains.isEmpty && types.isEmpty && loadType == nil { return nil } // would block everything
        var trigger: [String: Any] = ["url-filter": filter]
        if caseSensitive { trigger["url-filter-is-case-sensitive"] = true }
        var resourceTypes = types
        if resourceTypes.isEmpty && !negTypes.isEmpty { resourceTypes = allTypes.filter { !negTypes.contains($0) } }
        if !resourceTypes.isEmpty { trigger["resource-type"] = resourceTypes.reduce(into: [String]()) { if !$0.contains($1) { $0.append($1) } } }
        if childFrameOnly && Set(resourceTypes) == ["document"] { trigger["load-context"] = ["child-frame"] }
        if let loadType { trigger["load-type"] = [loadType] }
        if !ifDomains.isEmpty { trigger["if-domain"] = ifDomains.map { "*" + $0 } }
        if !unlessDomains.isEmpty { trigger["unless-domain"] = unlessDomains.map { "*" + $0 } }
        let action = isException ? "ignore-previous-rules" : "block"
        return NetworkRule(json: ["trigger": trigger, "action": ["type": action]], isException: isException, isDocumentException: false)
    }

    /// "||example.com^" -> "example.com"; nil when the pattern is not a plain host.
    static func documentHost(_ pattern: String) -> String? {
        var p = pattern
        if p.hasPrefix("||") { p.removeFirst(2) }
        while p.hasSuffix("^") || p.hasSuffix("/") || p.hasSuffix("|") { p.removeLast() }
        return cleanDomain(p)
    }

    /// Translates a filter pattern into the regular-expression subset WebKit accepts
    /// (no alternation, no counted repetition): ||, |, ^ and * become anchors and classes.
    static func urlFilter(_ pattern0: String) -> String? {
        var p = pattern0
        if p.isEmpty || p == "*" { return ".*" }
        var out = ""
        if p.hasPrefix("||") {
            out = "^[^:]+://+([^:/]+\\.)?"
            p.removeFirst(2)
        } else if p.hasPrefix("|") {
            out = "^"
            p.removeFirst()
        }
        var endAnchor = false
        if p.hasSuffix("|") {
            endAnchor = true
            p.removeLast()
        }
        while p.hasPrefix("*") { p.removeFirst() } // a leading wildcard is implicit and slow
        if p.isEmpty { return out.isEmpty ? ".*" : nil }
        let chars = Array(p)
        for (i, ch) in chars.enumerated() {
            switch ch {
            case "*":
                if i < chars.count - 1 { out += ".*" } // a trailing wildcard is implicit
            case "^":
                // A separator: anything but a letter, digit or _ - . %. WebKit has no "or end of
                // address", but every URL it checks has at least "/" after the host.
                out += "[^a-zA-Z0-9_.%-]"
            case ".", "+", "?", "$", "(", ")", "[", "]", "{", "}", "\\", "|":
                out += "\\" + String(ch)
            default:
                out.append(ch)
            }
        }
        if endAnchor { out += "$" }
        return out
    }
}
