using System.Reflection;
using System.Text.Json;
using DogBrowser.Core.Sites;

namespace DogBrowser.App.Browser;

/// <summary>Builds the script injected into every page (see page-script.js).</summary>
public static class PageScript
{
    private static readonly Lazy<string> Template = new(() =>
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("DogBrowser.page-script.js")
                           ?? throw new InvalidOperationException("page-script.js is not embedded.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });

    public static string Build(SiteRuleSet sites, bool adblock)
    {
        var config = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["linksInPlace"] = sites.LinksInPlaceDomains,
            ["adblock"] = adblock,
            ["generic"] = adblock,
        });
        return Template.Value.Replace("__DOG_CONFIG__", config);
    }

    /// <summary>Script that adds hide rules through a constructed stylesheet (not blocked by a page's CSP).</summary>
    public static string InsertHideRules(IEnumerable<string> selectors)
    {
        // One rule per selector: an invalid selector then drops only its own rule.
        var css = string.Join('\n', selectors.Select(s => s + "{display:none!important}"));
        if (css.Length == 0)
            return "";
        return "(()=>{try{const s=new CSSStyleSheet();s.replaceSync(" + JsonSerializer.Serialize(css) +
               ");document.adoptedStyleSheets=[...document.adoptedStyleSheets,s];}catch(e){}})();";
    }
}
