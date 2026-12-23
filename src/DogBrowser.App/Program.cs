using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace DogBrowser.App;

/// <summary>
/// Custom entry point so only one Dog Browser runs per user: a second launch (for
/// example a link opened from another app once Dog is the default browser) hands its
/// arguments to the running instance and exits. Two instances would fight over the
/// same tree database.
/// </summary>
public static class Program
{
    private const string InstanceKey = "DogBrowser.Main";

    /// <summary>The profile this process runs ("--profile id"); null is the default profile.</summary>
    public static string? ProfileId { get; private set; }

    /// <summary>A private window: "--incognito", the name Chromium uses.</summary>
    public static bool IsPrivate { get; private set; }

    /// <summary>Reads "--profile id" from the command line.</summary>
    public static string? ProfileFromArgs(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count - 1; i++)
            if (args[i] == "--profile")
                return args[i + 1].Trim('"');
        return null;
    }

    [STAThread]
    public static int Main(string[] args)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        IsPrivate = args.Contains("--incognito");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (IsPrivate)
                return; // the text could name a page
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "DogBrowser-crash.txt"), e.ExceptionObject.ToString()); }
            catch { }
        };

        // One process per profile: each profile has its own window, and a second launch of the
        // same profile hands its arguments to the one already running.
        ProfileId = ProfileFromArgs(args);
        var key = ProfileId is null or DogBrowser.Core.Profiles.ProfileRegistry.DefaultId ? InstanceKey : $"DogBrowser.Profile.{ProfileId}";
        // A private window is always a new one, next to the profile's own window.
        if (!IsPrivate && AppInstance.FindOrRegisterForKey(key) is { IsCurrent: false } mainInstance)
        {
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            mainInstance.RedirectActivationToAsync(activation).AsTask().GetAwaiter().GetResult();
            return 0;
        }

        Application.Start(_ignored =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
        return 0;
    }
}
