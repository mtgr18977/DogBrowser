using System.Reflection;
using System.Text.Json;
using DogBrowser.Core.Appearance;
using DogBrowser.Core.Reader;

namespace DogBrowser.App.Browser;

/// <summary>
/// Builds the scripts of the reading mode (Browser/Reader). They run only when asked, never
/// on every page: Readability is about 90 KB.
/// </summary>
public static class ReaderScript
{
    private static string Resource(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
                           ?? throw new InvalidOperationException($"{name} is not embedded.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    // Readability and reader.js are wrapped in functions so they add one global only: __dogReader.
    private static readonly Lazy<string> Install = new(() =>
        "if (!window.__dogReader) {\n" +
        "const Readability = (function () { const module = undefined;\n" + Resource("DogBrowser.Readability.js") + "\nreturn Readability; })();\n" +
        "Object.defineProperty(window, '__dogReader', { value: (function (Readability) {\n" + Resource("DogBrowser.reader.js") + "\n})(Readability), configurable: true });\n" +
        "}\n");

    private static readonly Lazy<string> Readerable = new(() =>
        "(() => { try { const module = undefined;\n" + Resource("DogBrowser.Readability-readerable.js") +
        "\nreturn isProbablyReaderable(document); } catch (e) { return false; } })()");

    /// <summary>Opens the reading view, or closes it if open. The script's result is "opened", "closed" or "failed".</summary>
    public static string Toggle(ReaderSettings settings, bool appIsDark, Accent accent) =>
        "(() => {\n" + Install.Value + "return window.__dogReader.toggle(" + Config(settings, appIsDark, accent) + ");\n})()";

    /// <summary>Recolors an open reading view, e.g. after the browser's theme changed. Does nothing if it is closed.</summary>
    public static string Update(ReaderSettings settings, bool appIsDark, Accent accent) =>
        "(() => window.__dogReader ? window.__dogReader.update(" + Config(settings, appIsDark, accent) + ") : 'closed')()";

    public const string Close = "(() => window.__dogReader ? window.__dogReader.close() : 'closed')()";

    /// <summary>Whether the page looks like an article (Readability's quick check). Result: true or false.</summary>
    public static string IsReaderable => Readerable.Value;

    private static string Config(ReaderSettings settings, bool appIsDark, Accent accent)
    {
        var s = settings.Normalized();
        object Colors(ReaderTheme theme)
        {
            var c = (s with { Theme = theme }).ColorsFor(appIsDark, accent);
            return new
            {
                dark = c.IsDark,
                bg = c.Background.ToHex(),
                text = c.Text.ToHex(),
                muted = c.Muted.ToHex(),
                link = c.Link.ToHex(),
                divider = c.Divider.ToHex(),
                surface = c.Surface.ToHex(),
            };
        }

        return JsonSerializer.Serialize(new
        {
            prefs = new
            {
                theme = s.Theme.ToString().ToLowerInvariant(),
                font = s.Font.ToString().ToLowerInvariant(),
                size = s.Size,
                width = s.Width.ToString().ToLowerInvariant(),
            },
            colors = new
            {
                auto = Colors(ReaderTheme.Auto),
                light = Colors(ReaderTheme.Light),
                sepia = Colors(ReaderTheme.Sepia),
                dark = Colors(ReaderTheme.Dark),
            },
            lineCh = new
            {
                narrow = (s with { Width = ReaderWidth.Narrow }).MaxLineCh,
                medium = (s with { Width = ReaderWidth.Medium }).MaxLineCh,
                wide = (s with { Width = ReaderWidth.Wide }).MaxLineCh,
            },
            minSize = ReaderSettings.MinSize,
            maxSize = ReaderSettings.MaxSize,
        });
    }
}
