using DogBrowser.App.Browser;
using DogBrowser.App.Theming;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace DogBrowser.App;

public partial class App : Application
{
    private MainWindow? _window;
    private BrowserServices? _services;

    /// <summary>Set by --smoke-test: CI launches the real app and checks that the window loads.</summary>
    private string? _smokeFile;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _smokeTimer;

    public App()
    {
        InitializeComponent();
        // XAML errors say little on their own: note every resource that failed to resolve.
        DebugSettings.XamlResourceReferenceFailed += (_, e) =>
        {
            try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "DogBrowser-xaml.txt"), e.Message + "\n"); }
            catch { }
        };
        UnhandledException += (_, e) =>
        {
            if (_smokeFile is not null)
            {
                FinishSmokeTest($"fail: unhandled {e.Exception}");
                e.Handled = true;
                return;
            }
            // Never lose the tree because of a UI bug: log and keep running.
            try
            {
                File.AppendAllText(Path.Combine(BrowserServices.DefaultProfileDir, "errors.log"),
                    $"{DateTimeOffset.Now:O} {e.Exception}\n\n");
            }
            catch { }
            e.Handled = true;
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var cli = System.Environment.GetCommandLineArgs();
        var smoke = Array.IndexOf(cli, "--smoke-test");
        if (smoke >= 0 && smoke + 1 < cli.Length)
        {
            RunSmokeTest(cli[smoke + 1]);
            return;
        }

        var commandLine = cli.Skip(1).ToArray();
        var screenshotsDir = ScreenshotTour.OutputDir(commandLine);
        try
        {
            Launch(commandLine, screenshotsDir);
        }
        catch (Exception e) when (screenshotsDir is not null)
        {
            Directory.CreateDirectory(screenshotsDir);
            var report = Path.Combine(screenshotsDir, "erro.txt");
            File.WriteAllText(report, e + "\n\n");
            File.AppendAllText(report, $"App.xaml loaded: DogIconButton={Resources.ContainsKey("DogIconButton")}, merged dictionaries={Resources.MergedDictionaries.Count}\n\n");
            File.AppendAllText(report, ScreenshotTour.DiagnoseMainWindowXaml());
            Exit();
        }
    }

    private void Launch(string[] commandLine, string? screenshotsDir)
    {
        if (screenshotsDir is not null)
        {
            // A throwaway profile with a demo tree, so the pictures never show anyone's pages.
            var profile = Path.Combine(Path.GetTempPath(), $"DogBrowserScreenshots-{Guid.NewGuid():N}");
            _services = new BrowserServices(profile) { DemoFolder = Path.Combine(profile, "demo") };
            ScreenshotTour.Seed(_services);
        }
        else
        {
            _services = new BrowserServices(BrowserServices.DefaultProfileDir);
        }
        _services.Theme.Install(Resources);

        _window = new MainWindow(_services);
        _window.Closed += (_, _) => _services.Dispose();
        _window.Activate();

        _ = _services.Adblock.StartAsync();

        if (screenshotsDir is not null)
        {
            _ = ScreenshotTour.RunAsync(_window, _services, screenshotsDir);
            return;
        }

        if (UrlFromArguments(commandLine) is { } url)
            _window.OpenFromOutside(url);

        // A second launch (e.g. a link from another app) is redirected here.
        AppInstance.GetCurrent().Activated += (_, e) =>
        {
            var target = e.Kind switch
            {
                ExtendedActivationKind.Launch when e.Data is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs l
                    => UrlFromArguments(SplitArgs(l.Arguments)),
                ExtendedActivationKind.Protocol when e.Data is Windows.ApplicationModel.Activation.IProtocolActivatedEventArgs p
                    => p.Uri.ToString(),
                _ => null,
            };
            _window.DispatcherQueue.TryEnqueue(() =>
            {
                _window.BringToFront();
                if (target is not null)
                    _window.OpenFromOutside(target);
            });
        };
    }

    /// <summary>
    /// Opens the main window with a throwaway profile, loads a page, and after a few seconds
    /// writes "ok ..." or "fail ..." (with the full exception) to <paramref name="file"/>, then exits.
    /// </summary>
    private void RunSmokeTest(string file)
    {
        _smokeFile = file;
        try
        {
            var profile = Path.Combine(Path.GetTempPath(), "DogBrowserSmoke-" + Guid.NewGuid().ToString("N")[..8]);
            _services = new BrowserServices(profile);
            _services.Theme.Install(Resources);
            _window = new MainWindow(_services);
            _window.Activate();
            _ = _services.Adblock.StartAsync();
            _window.OpenFromOutside("https://example.com/");

            // Kept in a field: a timer only referenced by a local can be collected before it fires.
            var timer = _smokeTimer = _window.DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromSeconds(15);
            timer.IsRepeating = false;
            timer.Tick += (_, _) =>
            {
                var (ok, detail) = _window.SmokeCheck();
                FinishSmokeTest((ok ? "ok " : "fail ") + detail);
            };
            timer.Start();
        }
        catch (Exception ex)
        {
            FinishSmokeTest($"fail: {ex}");
        }
    }

    private void FinishSmokeTest(string result)
    {
        try { File.WriteAllText(_smokeFile!, result); } catch { }
        Exit();
    }

    private static string? UrlFromArguments(IEnumerable<string> args) =>
        args.Select(a => a.Trim('"')).FirstOrDefault(a =>
            a.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            a.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            (a.EndsWith(".html", StringComparison.OrdinalIgnoreCase) && File.Exists(a)));

    private static IEnumerable<string> SplitArgs(string? commandLine) =>
        (commandLine ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
}
