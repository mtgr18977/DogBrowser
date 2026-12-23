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
            e.Handled = true;
            if (Program.IsPrivate)
                return; // the text could name a page
            // Never lose the tree because of a UI bug: log and keep running.
            try
            {
                File.AppendAllText(Path.Combine(BrowserServices.DefaultProfileDir, "errors.log"),
                    $"{DateTimeOffset.Now:O} {e.Exception}\n\n");
            }
            catch { }
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var cli = System.Environment.GetCommandLineArgs();
        var smoke = Array.IndexOf(cli, "--smoke-test");
        if (smoke >= 0 && smoke + 1 < cli.Length)
        {
            var given = Array.IndexOf(cli, "--smoke-profile");
            RunSmokeTest(cli[smoke + 1], given >= 0 && given + 1 < cli.Length ? cli[given + 1] : null);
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
            var registry = DogBrowser.Core.Profiles.ProfileRegistry.Load(BrowserServices.DataRoot);
            var profile = registry.Get(Program.ProfileId);
            // A private window belongs to no profile: it cannot rename one, link its .conf or open the others.
            _services = Program.IsPrivate
                ? new BrowserServices(registry.DirectoryOf(profile), isPrivate: true) { Profile = profile with { ConfPath = null } }
                : new BrowserServices(registry.DirectoryOf(profile)) { Profile = profile, Profiles = registry };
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

        if (DogBrowser.Core.Navigation.LaunchArgs.UrlFrom(commandLine) is { } url)
            _window.OpenFromOutside(url);

        // A second launch (e.g. a link from another app) is redirected here.
        AppInstance.GetCurrent().Activated += (_, e) =>
        {
            var target = e.Kind switch
            {
                ExtendedActivationKind.Launch when e.Data is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs l
                    => DogBrowser.Core.Navigation.LaunchArgs.UrlFrom(DogBrowser.Core.Navigation.LaunchArgs.Split(l.Arguments)),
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
    /// The normal window also opens a private one on the same profile and looks for what it left on disk.
    /// </summary>
    private void RunSmokeTest(string file, string? givenProfile)
    {
        _smokeFile = file;
        try
        {
            var profile = givenProfile ?? Path.Combine(Path.GetTempPath(), "DogBrowserSmoke-" + Guid.NewGuid().ToString("N")[..8]);
            _services = new BrowserServices(profile, Program.IsPrivate);
            _services.Theme.Install(Resources);
            _window = new MainWindow(_services);
            _window.Activate();
            _ = _services.Adblock.StartAsync();
            _window.OpenFromOutside(Program.IsPrivate ? PrivateSmokePage : NormalSmokePage);

            // Poll every 2 s and pass as soon as the page is up; a cold runner can take a while
            // to start WebView2, so only give up after 60 s.
            // Kept in a field: a timer only referenced by a local can be collected before it fires.
            var started = DateTime.UtcNow;
            var timer = _smokeTimer = _window.DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromSeconds(2);
            timer.IsRepeating = true;
            timer.Tick += (_, _) =>
            {
                var (ok, detail) = _window.SmokeCheck();
                var waited = DateTime.UtcNow - started;
                if (ok || waited > TimeSpan.FromSeconds(60))
                {
                    timer.Stop();
                    detail += $" after={waited.TotalSeconds:F0}s";
                    if (ok && !Program.IsPrivate)
                        _ = SmokeTestPrivateWindowAsync(profile, detail);
                    else
                        FinishSmokeTest((ok ? "ok " : "fail ") + detail);
                }
            };
            timer.Start();
        }
        catch (Exception ex)
        {
            FinishSmokeTest($"fail: {ex}");
        }
    }

    private const string NormalSmokePage = "https://example.com/?janela-normal";
    private const string PrivateSmokePage = "https://example.com/?segredo-anonimo";

    private async Task SmokeTestPrivateWindowAsync(string profile, string detail)
    {
        try
        {
            var file = _smokeFile + ".private";
            using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(System.Environment.ProcessPath!)
            {
                ArgumentList = { "--incognito", "--smoke-test", file, "--smoke-profile", profile },
            })!;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            await child.WaitForExitAsync(limit.Token);
            var result = File.Exists(file) ? File.ReadAllText(file) : $"no result, exit code {child.ExitCode}";
            await Task.Delay(TimeSpan.FromSeconds(2)); // the engine writes a little after the window closes
            var (normal, _) = FilesWith(profile, NormalSmokePage);
            var (secret, unread) = FilesWith(profile, "segredo-anonimo");
            // The normal page has to be found, or the search itself does not work.
            var ok = result.StartsWith("ok", StringComparison.Ordinal) && normal.Count > 0 && secret.Count == 0;
            FinishSmokeTest($"{(ok ? "ok" : "fail")} {detail}\nprivate: {result}\ntraces of the normal page: {string.Join(", ", normal)}"
                + $"\ntraces of the private page: {(secret.Count == 0 ? "none" : string.Join(", ", secret))}\nin use, not read: {string.Join(", ", unread)}");
        }
        catch (Exception ex)
        {
            FinishSmokeTest($"fail: private window: {ex}");
        }
    }

    private static (List<string> Found, List<string> Unread) FilesWith(string folder, string text)
    {
        List<string> found = [], unread = [];
        var bytes = System.Text.Encoding.UTF8.GetBytes(text);
        foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(folder, path);
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                if (copy.GetBuffer().AsSpan(0, (int)copy.Length).IndexOf(bytes) >= 0)
                    found.Add(name);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                unread.Add(name);
            }
        }
        return (found, unread);
    }

    private void FinishSmokeTest(string result)
    {
        try { File.WriteAllText(_smokeFile!, result); } catch { }
        Exit();
    }
}
