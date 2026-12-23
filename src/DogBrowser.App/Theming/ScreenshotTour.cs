using System.Text.RegularExpressions;
using DogBrowser.App.Browser;
using DogBrowser.Core.Appearance;
using DogBrowser.Core.Persistence;
using Microsoft.UI.Xaml;

namespace DogBrowser.App.Theming;

/// <summary>
/// DogBrowser.exe --screenshots &lt;folder&gt; opens a demo tree in a throwaway profile, takes
/// a picture of the window in each theme, and quits. CI runs it so every change to the
/// look comes with real screenshots.
/// </summary>
internal static class ScreenshotTour
{
    private static readonly (string File, ThemeMode Mode, string Accent, bool Appearance)[] Shots =
    [
        ("1-claro-caramelo", ThemeMode.Light, "caramelo", false),
        ("2-escuro-caramelo", ThemeMode.Dark, "caramelo", false),
        ("3-claro-oceano", ThemeMode.Light, "oceano", false),
        ("4-escuro-floresta", ThemeMode.Dark, "floresta", false),
        ("5-claro-aparencia", ThemeMode.Light, "caramelo", true),
        ("6-escuro-aparencia-lavanda", ThemeMode.Dark, "lavanda", true),
    ];

    public static string? OutputDir(string[] args)
    {
        var i = Array.FindIndex(args, a => a.Equals("--screenshots", StringComparison.OrdinalIgnoreCase));
        return i < 0 ? null : Path.GetFullPath(i + 1 < args.Length ? args[i + 1] : "screenshots");
    }

    /// <summary>Writes the demo pages and the tree they hang in, and opens the article.</summary>
    public static void Seed(BrowserServices s)
    {
        var demo = s.DemoFolder!;
        Directory.CreateDirectory(demo);
        string Page(string file, string title)
        {
            File.WriteAllText(Path.Combine(demo, file), DemoHtml.Replace("{{TITLE}}", title));
            return $"https://{PageView.ScreenshotDemoHost}/{file}";
        }

        var bread = s.Trails.CreateTrailhead("Receitas de pão");
        var article = s.Trails.AddChildPage(bread.Id, Page("pao.html", "Pão de fermentação natural, passo a passo"), "Pão de fermentação natural");
        s.Trails.AddChildPage(article.Id, Page("levain.html", "Como alimentar o levain"), "Como alimentar o levain");
        s.Trails.AddChildPage(article.Id, Page("hidratacao.html", "Hidratação da massa"), "Hidratação da massa");
        s.Trails.AddChildPage(bread.Id, Page("farinhas.html", "Farinhas: qual escolher"), "Farinhas: qual escolher");

        var dog = s.Trails.CreateTrailhead("Dog Browser");
        s.Trails.AddChildPage(dog.Id, Page("winui.html", "WinUI 3: documentação"), "WinUI 3: documentação");
        s.Trails.AddChildPage(dog.Id, Page("webview2.html", "WebView2: eventos"), "WebView2: eventos");
        s.Trails.AddChildPage(dog.Id, Page("github.html", "dogbrowser no GitHub"), "dogbrowser no GitHub");

        var inbox = s.Trails.CreateTrailhead("Caixa de entrada");
        s.Trails.AddChildPage(inbox.Id, Page("inbox.html", "Caixa de entrada"), "Caixa de entrada");

        s.Db.SaveWindowState(new WindowState(1, new HashSet<long> { bread.Id, article.Id, dog.Id }, article.Id));
    }

    public static async Task RunAsync(MainWindow window, BrowserServices s, string outDir)
    {
        try
        {
            Directory.CreateDirectory(outDir);
            window.PrepareForScreenshots();
            await Task.Delay(TimeSpan.FromSeconds(8)); // WebView2 start-up and first paint

            foreach (var (file, mode, accent, appearance) in Shots)
            {
                s.Theme.Update(s.Theme.Settings with { Theme = mode, AccentId = accent });
                if (appearance)
                    window.ShowAppearance();
                await Task.Delay(TimeSpan.FromSeconds(2.5));
                await WindowCapture.SaveAsync(window.Hwnd, Path.Combine(outDir, file));
                if (appearance)
                    window.HideAppearance();
                await Task.Delay(TimeSpan.FromMilliseconds(500));
            }

            s.Theme.Update(s.Theme.Settings with { Theme = ThemeMode.Light, AccentId = "caramelo" });
            foreach (var (file, show) in new (string, Func<Task<Microsoft.UI.Xaml.Controls.MenuFlyout>>)[]
                     {
                         ("7-menu-buscador", window.ShowSearchMenuAsync),
                         ("8-menu-janelas-novas", window.ShowSiteMenuAsync),
                     })
            {
                var menu = await show();
                await Task.Delay(TimeSpan.FromSeconds(1.5));
                await WindowCapture.SaveAsync(window.Hwnd, Path.Combine(outDir, file));
                menu.Hide();
                await Task.Delay(TimeSpan.FromMilliseconds(500));
            }
        }
        catch (Exception e)
        {
            await File.WriteAllTextAsync(Path.Combine(outDir, "erro.txt"), e.ToString());
        }
        finally
        {
            Application.Current.Exit();
        }
    }

    /// <summary>
    /// When MainWindow.xaml fails to load, WinUI only says "XAML parsing failed". Parsing the
    /// window's content again with XamlReader (without code-behind hooks) gives line and column.
    /// </summary>
    public static string DiagnoseMainWindowXaml()
    {
        try
        {
            using var stream = typeof(ScreenshotTour).Assembly.GetManifestResourceStream("DogBrowser.MainWindow.xaml");
            if (stream is null)
                return "MainWindow.xaml not embedded.";
            var xaml = new StreamReader(stream).ReadToEnd();
            var start = xaml.IndexOf("<Grid x:Name=\"RootGrid\"", StringComparison.Ordinal);
            var end = xaml.LastIndexOf("</Window>", StringComparison.Ordinal);
            var body = xaml[start..end];
            // Drop what needs the compiled class: event handlers, x:Bind and typed templates.
            body = Regex.Replace(body, """\s[A-Za-z.]+="[A-Za-z]+_[A-Za-z]+"(?=[\s/>])""", "");
            body = Regex.Replace(body, """\s[A-Za-z.:]+="\{x:Bind[^"]*\}"(?=[\s/>])""", "");
            body = Regex.Replace(body, """\sx:DataType="[^"]*"(?=[\s/>])""", "");
            body = body.Replace("<Grid x:Name=\"RootGrid\"",
                "<Grid x:Name=\"RootGrid\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"");
            try
            {
                Microsoft.UI.Xaml.Markup.XamlReader.Load(body);
                return "XamlReader parsed the window's content without error (the problem is in the Window element or code-behind hooks).";
            }
            catch (Exception whole)
            {
                // Narrow it down: take out one element at a time; the ones whose removal lets
                // the rest parse are the culprits. Progress goes to a file in case of a crash.
                var log = Path.Combine(Path.GetTempPath(), "DogBrowser-xaml-bisect.txt");
                var doc = System.Xml.Linq.XDocument.Parse(body);
                var elements = doc.Root!.Descendants().Where(e => !e.Name.LocalName.Contains('.')).ToList();
                var culprits = new List<string>();
                for (var i = 0; i < elements.Count; i++)
                {
                    var trial = new System.Xml.Linq.XDocument(doc);
                    var target = trial.Root!.Descendants().Where(e => !e.Name.LocalName.Contains('.')).ElementAt(i);
                    var text = target.ToString();
                    var open = text[..text.IndexOf('>')].Trim();
                    File.AppendAllText(log, $"{i}: {open}\n");
                    target.Remove();
                    try
                    {
                        Microsoft.UI.Xaml.Markup.XamlReader.Load(trial.ToString());
                        culprits.Add(open);
                    }
                    catch (Exception) { }
                }
                return "XamlReader on the whole content: " + whole.Message + "\nRemoving any of these lets the rest load:\n" + string.Join("\n", culprits);
            }
        }
        catch (Exception e)
        {
            return "XamlReader: " + e.Message;
        }
    }

    private const string DemoHtml = """
        <!doctype html>
        <html lang="pt-BR">
        <head>
        <meta charset="utf-8">
        <meta name="color-scheme" content="light dark">
        <title>{{TITLE}}</title>
        <style>
          :root { --bg:#fff; --text:#1b1b1a; --muted:#62625e; --block:#efede8; }
          @media (prefers-color-scheme: dark) { :root { --bg:#151517; --text:#e6e6e3; --muted:#a1a19c; --block:#232326; } }
          body { margin:0; background:var(--bg); color:var(--text); font-family:Georgia, 'Times New Roman', serif; }
          article { max-width:640px; margin:0 auto; padding:56px 24px; display:flex; flex-direction:column; gap:18px; }
          .kicker { font:12px/1 'Segoe UI', sans-serif; letter-spacing:.08em; text-transform:uppercase; color:var(--muted); }
          h1 { margin:0; font-size:38px; line-height:1.15; font-weight:600; }
          .lede { margin:0; font-size:18px; line-height:1.6; color:var(--muted); }
          .figure { height:220px; border-radius:8px; background:var(--block); }
          h2 { margin:8px 0 0; font-size:22px; font-weight:600; }
          p { margin:0; font-size:17px; line-height:1.7; }
        </style>
        </head>
        <body>
        <article>
          <span class="kicker">Padaria do Bairro · Receitas</span>
          <h1>{{TITLE}}</h1>
          <p class="lede">Um guia sem pressa: do levain ao forno, com o tempo que cada etapa realmente pede.</p>
          <div class="figure"></div>
          <h2>1. Alimente o levain</h2>
          <p>Na véspera, misture partes iguais de farinha e água ao fermento. Ele está pronto quando dobra de volume e uma colherada flutua na água.</p>
          <p>Se ainda afundar, espere mais uma ou duas horas. Pressa aqui vira um pão denso depois.</p>
        </article>
        </body>
        </html>
        """;
}
