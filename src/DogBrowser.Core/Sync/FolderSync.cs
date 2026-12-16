using DogBrowser.Core.Persistence;
using DogBrowser.Core.Sites;
using DogBrowser.Core.Trails;

namespace DogBrowser.Core.Sync;

/// <param name="Merged">Local nodes created, changed or deleted.</param>
/// <param name="SiteRules">Site rules that changed.</param>
/// <param name="Settings">Settings that changed.</param>
/// <param name="Devices">Other computers whose files were read.</param>
/// <param name="Unreadable">Files skipped (being written by the cloud client, or not a sync file).</param>
public sealed record SyncResult(int Merged, int SiteRules, int Settings, int Devices, int Unreadable)
{
    public bool ChangedAnything => Merged + SiteRules + Settings > 0;
}

/// <summary>
/// Syncs through a folder that a cloud client keeps in sync (Google Drive for desktop,
/// OneDrive, Dropbox...). No account or API: the cloud client moves the files.
/// Use from the UI thread, like <see cref="TrailStore"/>.
/// </summary>
public sealed class FolderSync
{
    /// <summary>Settings that follow the user between computers. Device-specific ones (folder, device id) do not.</summary>
    public static readonly IReadOnlySet<string> SyncedSettingKeys = new HashSet<string> { "adblock.enabled", "search.template" };

    /// <summary>Settings under these prefixes also sync (theme, accent color...).</summary>
    public static readonly IReadOnlyList<string> SyncedSettingPrefixes = ["appearance.", "reader."];

    public static bool IsSyncedSetting(string key) =>
        SyncedSettingKeys.Contains(key) || SyncedSettingPrefixes.Any(p => key.StartsWith(p, StringComparison.Ordinal));

    public const string FilePrefix = "dog-";
    public const long MaxFileBytes = 64L * 1024 * 1024;
    public const string FileExtension = ".json";

    private readonly TrailStore _trails;
    private readonly SiteRuleSet _sites;
    private readonly SqliteStore _db;
    private readonly TimeProvider _clock;

    public FolderSync(string folder, string deviceId, string deviceName, TrailStore trails, SiteRuleSet sites, SqliteStore db, TimeProvider? clock = null)
    {
        Folder = folder;
        DeviceId = deviceId;
        DeviceName = deviceName;
        _trails = trails;
        _sites = sites;
        _db = db;
        _clock = clock ?? TimeProvider.System;
    }

    public string Folder { get; }
    public string DeviceId { get; }
    public string DeviceName { get; }
    public string OwnFile => Path.Combine(Folder, FilePrefix + DeviceId + FileExtension);
    public DateTimeOffset? LastPush { get; private set; }
    public DateTimeOffset? LastPull { get; private set; }

    /// <summary>Raised when a synced setting changed because of another computer.</summary>
    public event EventHandler<SyncedSetting>? SettingChanged;

    /// <summary>True for files written by other computers (used to filter file-watcher events).</summary>
    public bool IsOtherDeviceFile(string path)
    {
        var name = Path.GetFileName(path);
        return name.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase)
               && name.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase)
               && !string.Equals(Path.GetFullPath(path), Path.GetFullPath(OwnFile), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Reads every other computer's file and merges it in.</summary>
    public SyncResult Pull()
    {
        if (!Directory.Exists(Folder))
            return new SyncResult(0, 0, 0, 0, 0);

        int merged = 0, rules = 0, settings = 0, devices = 0, unreadable = 0;
        foreach (var file in Directory.EnumerateFiles(Folder, FilePrefix + "*" + FileExtension).Where(IsOtherDeviceFile))
        {
            SyncDocument? doc;
            try
            {
                // A real file is a few MB at most; a huge one (by mistake or on purpose) is skipped
                // instead of filling memory on every start.
                doc = new FileInfo(file).Length > MaxFileBytes ? null : SyncDocument.Parse(File.ReadAllText(file));
            }
            catch (IOException)
            {
                doc = null; // the cloud client is writing it; the watcher will tell us again
            }
            if (doc is null || doc.DeviceId == DeviceId)
            {
                unreadable++;
                continue;
            }
            devices++;
            merged += _trails.ApplyRemote(doc.Nodes, doc.Tombstones);
            rules += _sites.Merge(doc.SiteRules.Select(r => r.ToRule())).Count;
            settings += MergeSettings(doc.Settings);
        }
        LastPull = _clock.GetUtcNow();
        return new SyncResult(merged, rules, settings, devices, unreadable);
    }

    /// <summary>Writes this computer's file (atomically, so readers never see half a file).</summary>
    public void Push()
    {
        Directory.CreateDirectory(Folder);
        var doc = new SyncDocument
        {
            DeviceId = DeviceId,
            DeviceName = DeviceName,
            WrittenAt = _clock.GetUtcNow(),
            Nodes = _trails.ExportForSync(),
            Tombstones = _trails.Tombstones,
            SiteRules = _sites.UserRules.Select(SyncSiteRule.From).ToList(),
            Settings = _db.LoadSettings().Where(s => IsSyncedSetting(s.Key)).ToList(),
        };
        var temp = Path.Combine(Folder, $".{FilePrefix}{DeviceId}.tmp");
        File.WriteAllText(temp, doc.ToJson());
        File.Move(temp, OwnFile, overwrite: true);
        LastPush = doc.WrittenAt;
    }

    private int MergeSettings(IEnumerable<SyncedSetting> remote)
    {
        var local = _db.LoadSettings().ToDictionary(s => s.Key);
        var count = 0;
        foreach (var r in remote)
        {
            if (!IsSyncedSetting(r.Key))
                continue;
            if (local.TryGetValue(r.Key, out var l) && l.UpdatedAt >= r.UpdatedAt)
                continue;
            _db.SetSetting(r.Key, r.Value, r.UpdatedAt);
            SettingChanged?.Invoke(this, r);
            count++;
        }
        return count;
    }

    /// <summary>
    /// Finds the folder Google Drive for desktop mirrors ("Meu Drive" / "My Drive" on its
    /// virtual drive, or under the user profile) and returns a "DogBrowser" folder inside it.
    /// Returns null if Google Drive for desktop does not seem to be installed.
    /// </summary>
    public static string? DetectGoogleDriveFolder(IEnumerable<string>? roots = null)
    {
        string[] names = ["Meu Drive", "My Drive", "Mi unidad", "Mon Drive", "Mein Ablage"];
        roots ??= DriveInfo.GetDrives().Where(d => d.IsReady).Select(d => d.RootDirectory.FullName)
            .Append(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Google Drive"));
        foreach (var root in roots)
        {
            foreach (var name in names)
            {
                var candidate = Path.Combine(root, name);
                if (Directory.Exists(candidate))
                    return Path.Combine(candidate, "DogBrowser");
            }
        }
        return null;
    }
}
