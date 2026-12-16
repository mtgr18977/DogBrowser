using System.Globalization;
using System.Text;
using DogBrowser.Core.Sites;

namespace DogBrowser.Core.Config;

/// <summary>What a .conf file holds: settings (by their internal key) and per-site rules.</summary>
public sealed record DogConfigData(IReadOnlyDictionary<string, string> Settings, IReadOnlyList<SiteRule> Sites, IReadOnlyList<string> Warnings);

/// <summary>
/// The readable, portable settings file ("dog.conf"): themes, sidebar, ad blocker, search,
/// updates and site rules, in Portuguese, one setting per line. No passwords, cookies or pages.
/// Unknown lines are kept out with a warning instead of failing, so files from newer
/// versions still load.
/// </summary>
public static class DogConfig
{
    public const string FileExtension = ".conf";

    private enum Kind { Bool, Text, Int, Choice }

    private sealed record Entry(string Section, string Key, string SettingKey, Kind Kind, string Comment,
        (string Conf, string Setting)[]? Choices = null, int Min = 0, int Max = 0);

    private static readonly Entry[] Entries =
    [
        new("aparencia", "tema", "appearance.theme", Kind.Choice, "sistema, claro ou escuro",
            [("sistema", "system"), ("claro", "light"), ("escuro", "dark")]),
        new("aparencia", "destaque", "appearance.accent", Kind.Choice, "caramelo, oceano, floresta, lavanda, cereja ou grafite",
            [("caramelo", "caramelo"), ("oceano", "oceano"), ("floresta", "floresta"), ("lavanda", "lavanda"), ("cereja", "cereja"), ("grafite", "grafite")]),
        new("aparencia", "mica", "appearance.mica", Kind.Bool, "fundo translúcido do Windows 11"),
        new("aparencia", "sites_seguem_tema", "appearance.pages-follow-theme", Kind.Bool, "pede aos sites o mesmo tema claro/escuro"),
        new("leitura", "tema", "reader.theme", Kind.Choice, "modo de leitura: automatico (segue o tema), claro, sepia ou escuro",
            [("automatico", "auto"), ("claro", "light"), ("sepia", "sepia"), ("escuro", "dark")]),
        new("leitura", "fonte", "reader.font", Kind.Choice, "serifa ou sem_serifa",
            [("serifa", "serif"), ("sem_serifa", "sans")]),
        new("leitura", "tamanho", "reader.size", Kind.Int, "tamanho do texto em pixels, de 14 a 32", Min: 14, Max: 32),
        new("leitura", "largura", "reader.width", Kind.Choice, "largura da coluna: estreita, media ou larga",
            [("estreita", "narrow"), ("media", "medium"), ("larga", "wide")]),
        new("barra_lateral", "largura", "layout.sidebarWidth", Kind.Int, "em pixels, de 200 a 640", Min: 200, Max: 640),
        new("bloqueador", "ligado", "adblock.enabled", Kind.Bool, "bloqueador de anúncios"),
        new("busca", "modelo", "search.template", Kind.Text, "endereço de busca; {0} é o que você digitou"),
        new("atualizacoes", "procurar_ao_abrir", "update.auto", Kind.Bool, "procura versão nova uma vez por dia"),
    ];

    /// <summary>The settings a .conf covers (the rest, like the sync folder, stays on each computer).</summary>
    public static IReadOnlyCollection<string> SettingKeys { get; } = Entries.Select(e => e.SettingKey).ToHashSet();

    public static string Export(Func<string, string?> getSetting, IEnumerable<SiteRule> userRules, string? profileName = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Dog Browser: configurações");
        if (!string.IsNullOrEmpty(profileName))
            sb.AppendLine($"# Perfil: {profileName}");
        sb.AppendLine("# Edite à vontade: sim/não, uma configuração por linha. Linhas com # são comentários.");
        sb.AppendLine("# Não guarda senhas, cookies nem páginas.");

        foreach (var section in Entries.GroupBy(e => e.Section))
        {
            var lines = new List<string>();
            foreach (var e in section)
            {
                if (getSetting(e.SettingKey) is not { } raw)
                    continue;
                if (ToConf(e, raw) is not { } value)
                    continue;
                lines.Add($"# {e.Comment}");
                lines.Add($"{e.Key} = {value}");
            }
            if (lines.Count == 0)
                continue;
            sb.AppendLine();
            sb.AppendLine($"[{section.Key}]");
            foreach (var l in lines)
                sb.AppendLine(l);
        }

        var rules = userRules.OrderBy(r => r.Domain, StringComparer.OrdinalIgnoreCase).ToList();
        if (rules.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("[sites]");
            sb.AppendLine("# domínio = links_no_lugar, bloqueador_pausado, popups_como_pagina ou popups_sempre (ou: padrao)");
            foreach (var r in rules)
                sb.AppendLine($"{r.Domain} = {SiteFlags(r)}");
        }
        return sb.ToString();
    }

    public static DogConfigData Parse(string text)
    {
        var settings = new Dictionary<string, string>();
        var sites = new List<SiteRule>();
        var warnings = new List<string>();
        var section = "";
        var lineNo = 0;
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            lineNo++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';'))
                continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = Normalize(line[1..^1]);
                continue;
            }
            var eq = line.IndexOf('=');
            if (eq <= 0)
            {
                warnings.Add($"Linha {lineNo}: sem \"=\", ignorada.");
                continue;
            }
            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();

            if (section == "sites")
            {
                if (ParseSite(key, value) is { } rule)
                    sites.Add(rule);
                else
                    warnings.Add($"Linha {lineNo}: regra de site \"{value}\" não reconhecida.");
                continue;
            }

            var entry = Entries.FirstOrDefault(e => e.Section == section && e.Key == Normalize(key));
            if (entry is null)
            {
                warnings.Add($"Linha {lineNo}: \"{key}\" em [{section}] não existe nesta versão, ignorada.");
                continue;
            }
            if (ToSetting(entry, value) is { } setting)
                settings[entry.SettingKey] = setting;
            else
                warnings.Add($"Linha {lineNo}: valor \"{value}\" não serve para {key} ({entry.Comment}).");
        }
        return new DogConfigData(settings, sites, warnings);
    }

    private static string? ToConf(Entry e, string raw) => e.Kind switch
    {
        Kind.Bool => bool.TryParse(raw, out var b) ? (b ? "sim" : "não") : null,
        Kind.Choice => e.Choices!.FirstOrDefault(c => string.Equals(c.Setting, raw, StringComparison.OrdinalIgnoreCase)).Conf,
        Kind.Int => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i.ToString(CultureInfo.InvariantCulture) : null,
        _ => raw,
    };

    private static string? ToSetting(Entry e, string value)
    {
        switch (e.Kind)
        {
            case Kind.Bool:
                return Normalize(value) switch
                {
                    "sim" or "s" or "true" or "1" or "ligado" or "yes" => "true",
                    "nao" or "n" or "false" or "0" or "desligado" or "no" => "false",
                    _ => null,
                };
            case Kind.Choice:
                var v = Normalize(value);
                return e.Choices!.FirstOrDefault(c => c.Conf == v || c.Setting == v).Setting;
            case Kind.Int:
                return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)
                    ? Math.Clamp(i, e.Min, e.Max).ToString(CultureInfo.InvariantCulture) : null;
            default:
                return value.Length > 0 ? value : null;
        }
    }

    private static string SiteFlags(SiteRule r)
    {
        var flags = new List<string>();
        if (r.LinksInPlace)
            flags.Add("links_no_lugar");
        if (r.AdblockPaused)
            flags.Add("bloqueador_pausado");
        if (r.PopupPolicy == PopupPolicy.AlwaysPage)
            flags.Add("popups_como_pagina");
        if (r.PopupPolicy == PopupPolicy.AlwaysPopup)
            flags.Add("popups_sempre");
        return flags.Count == 0 ? "padrao" : string.Join(", ", flags);
    }

    private static SiteRule? ParseSite(string domain, string value)
    {
        domain = domain.Trim().ToLowerInvariant();
        if (domain.Length == 0 || domain.Contains(' ') || domain.Contains('/'))
            return null;
        var rule = new SiteRule(domain);
        foreach (var flag in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Normalize))
        {
            rule = flag switch
            {
                "links_no_lugar" => rule with { LinksInPlace = true },
                "bloqueador_pausado" => rule with { AdblockPaused = true },
                "popups_como_pagina" => rule with { PopupPolicy = PopupPolicy.AlwaysPage },
                "popups_sempre" => rule with { PopupPolicy = PopupPolicy.AlwaysPopup },
                "padrao" => rule,
                _ => null!,
            };
            if (rule is null)
                return null;
        }
        return rule;
    }

    /// <summary>Lower case, no accents, spaces and hyphens as underscores ("Barra lateral" = "barra_lateral").</summary>
    private static string Normalize(string s) =>
        Trails.TrailSearch.Fold(s).Replace(' ', '_').Replace('-', '_');
}
