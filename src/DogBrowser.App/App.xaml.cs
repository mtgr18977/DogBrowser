using DogBrowser.App.Browser;
using DogBrowser.App.Theming;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace DogBrowser.App;

public partial class App : Application
{
    private MainWindow? _window;
    private BrowserServices? _services;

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
        var commandLine = System.Environment.GetCommandLineArgs().Skip(1).ToArray();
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

    private static string? UrlFromArguments(IEnumerable<string> args) =>
        args.Select(a => a.Trim('"')).FirstOrDefault(a =>
            a.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            a.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            (a.EndsWith(".html", StringComparison.OrdinalIgnoreCase) && File.Exists(a)));

    private static IEnumerable<string> SplitArgs(string? commandLine) =>
        (commandLine ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
}
