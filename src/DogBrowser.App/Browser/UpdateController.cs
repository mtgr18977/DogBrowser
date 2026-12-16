using System.Diagnostics;
using System.Runtime.InteropServices;
using DogBrowser.Core.Persistence;
using DogBrowser.Core.Updates;

namespace DogBrowser.App.Browser;

/// <summary>
/// Looks for a newer release once a day and installs it on request: downloads the setup,
/// runs it silently over the current install (data in %LOCALAPPDATA%\DogBrowser is kept),
/// and the setup reopens Dog when it is done.
/// </summary>
public sealed class UpdateController
{
    public const string AutoSetting = "update.auto";
    private const string LastCheckSetting = "update.lastCheck";
    private static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    private readonly SqliteStore _db;
    private readonly UpdateChecker _checker = new(new HttpClient { Timeout = TimeSpan.FromMinutes(10) });

    public UpdateController(SqliteStore db) => _db = db;

    public static Version CurrentVersion
    {
        get
        {
            var v = typeof(UpdateController).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
        }
    }

    /// <summary>Installed by the setup (and so updatable by it), rather than run from a zip.</summary>
    public static bool IsInstalled => File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    public bool AutoCheck
    {
        get => _db.GetSetting(AutoSetting) != "false";
        set => _db.SetSetting(AutoSetting, value ? "true" : "false");
    }

    public UpdateInfo? Available { get; private set; }

    /// <summary>The daily check at start-up. Quiet on any failure (offline, rate limit...).</summary>
    public async Task<UpdateInfo?> CheckIfDueAsync()
    {
        if (!AutoCheck || !UpdateChecker.IsDue(_db.GetSetting(LastCheckSetting), DateTimeOffset.UtcNow, Interval))
            return null;
        try
        {
            return await CheckNowAsync();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>Checks right away ("Procurar atualizações"). Throws on network errors.</summary>
    public async Task<UpdateInfo?> CheckNowAsync()
    {
        Available = await _checker.CheckAsync(CurrentVersion, RuntimeInformation.ProcessArchitecture);
        _db.SetSetting(LastCheckSetting, DateTimeOffset.UtcNow.ToString("O"));
        return Available;
    }

    /// <summary>
    /// Downloads and starts the setup. The caller closes the app right after, so the setup
    /// can replace the files; /RELAUNCH makes the setup open Dog again at the end.
    /// </summary>
    public async Task StartInstallAsync(UpdateInfo update, IProgress<double>? progress = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "DogBrowser-update");
        var setup = await _checker.DownloadAsync(update, dir, progress);
        Process.Start(new ProcessStartInfo(setup, "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RELAUNCH=1")
        {
            UseShellExecute = true,
        });
    }
}
