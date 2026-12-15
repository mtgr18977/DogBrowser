using DogBrowser.Core.Navigation;

namespace DogBrowser.Core.Sites;

/// <summary>
/// The per-site rules, with built-in defaults for web apps where opening every
/// link as a new page would be wrong (mail clients, chat apps, video sites).
/// </summary>
public sealed class SiteRuleSet
{
    /// <summary>Web apps whose internal links stay in the same page by default.</summary>
    public static readonly IReadOnlyList<SiteRule> Defaults =
    [
        new("mail.google.com", LinksInPlace: true),
        new("calendar.google.com", LinksInPlace: true),
        new("docs.google.com", LinksInPlace: true),
        new("drive.google.com", LinksInPlace: true),
        new("accounts.google.com", LinksInPlace: true),
        new("youtube.com", LinksInPlace: true),
        new("fastmail.com", LinksInPlace: true),
        new("claude.ai", LinksInPlace: true),
        new("outlook.live.com", LinksInPlace: true),
        new("outlook.office.com", LinksInPlace: true),
        new("web.whatsapp.com", LinksInPlace: true),
    ];

    private readonly Dictionary<string, SiteRule> _rules = new(StringComparer.OrdinalIgnoreCase);

    public SiteRuleSet(IEnumerable<SiteRule>? userRules = null)
    {
        foreach (var r in Defaults)
            _rules[r.Domain] = r;
        foreach (var r in userRules ?? [])
            _rules[r.Domain] = r;
    }

    public event EventHandler<SiteRule>? Changed;

    public IReadOnlyCollection<SiteRule> All => _rules.Values;

    /// <summary>The most specific rule for a URL or host ("mail.google.com" beats "google.com").</summary>
    public SiteRule For(string? urlOrHost)
    {
        var host = urlOrHost is null ? null
            : urlOrHost.Contains("://", StringComparison.Ordinal) ? UrlNormalizer.HostOf(urlOrHost)
            : urlOrHost.ToLowerInvariant();
        if (string.IsNullOrEmpty(host))
            return new SiteRule("");
        for (var h = host; ; )
        {
            if (_rules.TryGetValue(h, out var rule))
                return rule;
            var dot = h.IndexOf('.');
            if (dot < 0 || dot == h.Length - 1)
                break;
            h = h[(dot + 1)..];
        }
        return new SiteRule(host);
    }

    public void Set(SiteRule rule)
    {
        _rules[rule.Domain] = rule;
        Changed?.Invoke(this, rule);
    }

    /// <summary>Domains with links-in-place on, for the injected page script.</summary>
    public IReadOnlyList<string> LinksInPlaceDomains =>
        _rules.Values.Where(r => r.LinksInPlace).Select(r => r.Domain).OrderBy(d => d).ToList();
}
