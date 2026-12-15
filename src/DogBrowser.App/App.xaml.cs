using DogBrowser.App.Browser;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace DogBrowser.App;

public partial class App : Application
{
    private MainWindow? _window;
    private BrowserServices? _services;

    /// <summary>Set by --smoke-test: CI launches the real app and checks that the window loads.</summary>
    private string? _smokeFile;

    public App()
    {
        InitializeComponent();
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

        _services = new BrowserServices(BrowserServices.DefaultProfileDir);
        _window = new MainWindow(_services);
        _window.Closed += (_, _) => _services.Dispose();
        _window.Activate();

        _ = _services.Adblock.StartAsync();

        if (UrlFromArguments(System.Environment.GetCommandLineArgs().Skip(1)) is { } url)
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
            _window = new MainWindow(_services);
            _window.Activate();
            _ = _services.Adblock.StartAsync();
            _window.OpenFromOutside("https://example.com/");

            var timer = _window.DispatcherQueue.CreateTimer();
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
            try { File.WriteAllText(_smokeFile!, $"fail: {ex}\n"); } catch { }
            if (ex is Microsoft.UI.Xaml.Markup.XamlParseException)
                XamlProbe.Run(_smokeFile!);
            Exit();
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
