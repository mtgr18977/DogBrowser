using DogBrowser.Core.Config;
using DogBrowser.Core.Persistence;
using DogBrowser.Core.Profiles;
using Microsoft.UI.Dispatching;

namespace DogBrowser.App.Browser;

/// <summary>
/// Reads and writes the readable settings file (.conf). A profile can be linked to one:
/// at start Dog loads it if it changed since the last time, and while Dog runs every change
/// to a covered setting is written back, so the same file (in Google Drive, say) can carry
/// the same look and rules to another computer or another profile.
/// </summary>
public sealed class ConfController
{
    private const string ImportedAtSetting = "conf.syncedAt";

    private readonly BrowserServices _s;
    private readonly DispatcherQueueTimer _writeTimer;
    private bool _applying;

    public ConfController(BrowserServices services, DispatcherQueue dispatcher)
    {
        _s = services;
        _writeTimer = dispatcher.CreateTimer();
        _writeTimer.Interval = TimeSpan.FromSeconds(1.5);
        _writeTimer.IsRepeating = false;
        _writeTimer.Tick += (_, _) => WriteLinked();
        _s.Db.SettingWritten += key =>
        {
            if (!_applying && LinkedPath is not null && DogConfig.SettingKeys.Contains(key))
                ScheduleWrite();
        };
        _s.Db.SiteRuleWritten += _ =>
        {
            if (!_applying && LinkedPath is not null)
                ScheduleWrite();
        };
    }

    /// <summary>Raised for each setting a .conf changed, so the window applies it right away.</summary>
    public event Action<string, string>? SettingApplied;

    public string? LinkedPath => _s.Profile is { ConfPath: { Length: > 0 } p } ? p : null;

    public string Export() => DogConfig.Export(_s.Db.GetSetting, _s.Sites.UserRules, _s.Profile.Name);

    public void ExportTo(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        var temp = path + ".tmp";
        File.WriteAllText(temp, Export());
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Applies a .conf file. Returns the warnings (lines it did not understand).</summary>
    public IReadOnlyList<string> ImportFrom(string path)
    {
        var data = DogConfig.Parse(File.ReadAllText(path));
        _applying = true;
        try
        {
            foreach (var (key, value) in data.Settings)
            {
                if (_s.Db.GetSetting(key) == value)
                    continue;
                _s.Db.SetSetting(key, value);
                SettingApplied?.Invoke(key, value);
            }
            foreach (var rule in data.Sites)
                if (_s.Sites.For(rule.Domain) is var current && (current.Domain != rule.Domain || current with { UpdatedAt = default } != rule))
                    _s.Sites.Set(rule);
        }
        finally
        {
            _applying = false;
        }
        return data.Warnings;
    }

    /// <summary>At start: load the linked file if someone (another computer, a text editor) changed it.</summary>
    public IReadOnlyList<string> LoadLinkedIfChanged()
    {
        if (LinkedPath is not { } path || !File.Exists(path))
            return [];
        var stamp = File.GetLastWriteTimeUtc(path).ToString("O");
        if (_s.Db.GetSetting(ImportedAtSetting) == stamp)
            return [];
        var warnings = ImportFrom(path);
        _s.Db.SetSetting(ImportedAtSetting, stamp);
        return warnings;
    }

    /// <summary>Links this profile to a file. An existing file is loaded; a new one is created from the current settings.</summary>
    public IReadOnlyList<string> Link(string path)
    {
        if (_s.Profiles is not { } registry)
            return [];
        var profile = registry.Update(_s.Profile with { ConfPath = path });
        SetProfile(profile);
        if (File.Exists(path))
        {
            var warnings = ImportFrom(path);
            _s.Db.SetSetting(ImportedAtSetting, File.GetLastWriteTimeUtc(path).ToString("O"));
            return warnings;
        }
        WriteLinked();
        return [];
    }

    public void Unlink()
    {
        if (_s.Profiles is not { } registry)
            return;
        SetProfile(registry.Update(_s.Profile with { ConfPath = null }));
    }

    private void SetProfile(ProfileInfo profile) => _s.Profile = profile;

    private void ScheduleWrite()
    {
        _writeTimer.Stop();
        _writeTimer.Start();
    }

    private void WriteLinked()
    {
        if (LinkedPath is not { } path)
            return;
        try
        {
            ExportTo(path);
            _s.Db.SetSetting(ImportedAtSetting, File.GetLastWriteTimeUtc(path).ToString("O"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Drive not mounted right now: the next change tries again.
        }
    }
}
