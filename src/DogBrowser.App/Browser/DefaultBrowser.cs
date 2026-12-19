using System.Diagnostics;
using System.Runtime.InteropServices;
using DogBrowser.Core.Navigation;
using Microsoft.Win32;

namespace DogBrowser.App.Browser;

/// <summary>
/// Registers Dog with Windows as a browser and opens the Default apps page for it. Windows 10
/// and 11 never let an app make itself the default: the user confirms in Settings. The
/// installer writes the same keys (installer\DogBrowser.iss); this class writes them again for
/// the current user when they are missing, for the portable zip or an older install.
/// </summary>
internal static class DefaultBrowser
{
    /// <summary>The name under Software\RegisteredApplications, shown in Settings.</summary>
    public const string RegisteredName = "Dog Browser";
    private const string ClientKey = @"Software\Clients\StartMenuInternet\DogBrowser";
    private const string CapabilitiesKey = ClientKey + @"\Capabilities";
    /// <summary>One ProgId for links and page files, as Chrome and Edge do.</summary>
    public const string ProgId = "DogBrowserHTML";
    private static readonly string[] Schemes = ["http", "https"];

    private static string ExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "DogBrowser.exe");

    /// <summary>Where Dog is registered: per user, for the whole machine, or not at all.</summary>
    public static RegistryHive? RegisteredIn()
    {
        foreach (var (hive, root) in new[] { (RegistryHive.CurrentUser, Registry.CurrentUser), (RegistryHive.LocalMachine, Registry.LocalMachine) })
        {
            using var apps = root.OpenSubKey(@"Software\RegisteredApplications");
            if (apps?.GetValue(RegisteredName) is not string) continue;
            using var command = root.OpenSubKey($@"Software\Classes\{ProgId}\shell\open\command");
            if (command?.GetValue(null) is string cmd && ExeFromCommand(cmd) is { } exe && File.Exists(exe))
                return hive;
        }
        return null;
    }

    /// <summary>True when https links already open in Dog.</summary>
    public static bool IsDefault()
    {
        // Windows 11 builds from 2025 keep the choice in UserChoiceLatest; older ones in UserChoice.
        foreach (var sub in new[] { "UserChoiceLatest", "UserChoice" })
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\{sub}");
            using var nested = key?.OpenSubKey("ProgId");
            if ((key?.GetValue("ProgId") ?? nested?.GetValue("ProgId")) is string progId)
                return string.Equals(progId, ProgId, StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    /// <summary>Writes the browser registration for the current user, pointing at this exe.</summary>
    public static void RegisterForCurrentUser()
    {
        var exe = ExePath;
        var icon = $"\"{exe}\",0";
        var root = Registry.CurrentUser;

        using (var progId = root.CreateSubKey($@"Software\Classes\{ProgId}"))
        {
            progId.SetValue(null, "Dog Browser HTML Document");
            progId.SetValue("URL Protocol", "");
            using (var di = progId.CreateSubKey("DefaultIcon")) di.SetValue(null, icon);
            using (var app = progId.CreateSubKey("Application"))
            {
                app.SetValue("ApplicationName", "Dog Browser");
                app.SetValue("ApplicationIcon", icon);
            }
            using var cmd = progId.CreateSubKey(@"shell\open\command");
            cmd.SetValue(null, $"\"{exe}\" \"%1\"");
        }

        using (var client = root.CreateSubKey(ClientKey))
        {
            client.SetValue(null, "Dog Browser");
            using (var di = client.CreateSubKey("DefaultIcon")) di.SetValue(null, icon);
            using (var cmd = client.CreateSubKey(@"shell\open\command")) cmd.SetValue(null, $"\"{exe}\"");
            using var caps = client.CreateSubKey("Capabilities");
            caps.SetValue("ApplicationName", "Dog Browser");
            caps.SetValue("ApplicationDescription", "Navegador com farejadas: suas páginas em árvore, sem abas.");
            caps.SetValue("ApplicationIcon", icon);
            using (var sm = caps.CreateSubKey("StartMenu")) sm.SetValue("StartMenuInternet", "DogBrowser");
            using (var files = caps.CreateSubKey("FileAssociations"))
                foreach (var ext in LaunchArgs.PageExtensions) files.SetValue(ext, ProgId);
            using var urls = caps.CreateSubKey("URLAssociations");
            foreach (var scheme in Schemes) urls.SetValue(scheme, ProgId);
        }

        foreach (var ext in LaunchArgs.PageExtensions)
        {
            using var open = root.CreateSubKey($@"Software\Classes\{ext}\OpenWithProgids");
            open.SetValue(ProgId, "");
        }

        using (var apps = root.CreateSubKey(@"Software\RegisteredApplications"))
            apps.SetValue(RegisteredName, CapabilitiesKey);

        SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>
    /// Registers Dog if needed and opens Settings > Default apps straight on Dog's page, where
    /// "Definir padrão" moves links and page files over in one click.
    /// </summary>
    public static void OpenSettings()
    {
        var hive = RegisteredIn();
        if (hive is null)
        {
            RegisterForCurrentUser();
            hive = RegistryHive.CurrentUser;
        }
        var param = hive == RegistryHive.LocalMachine ? "registeredAppMachine" : "registeredAppUser";
        try
        {
            Launch($"ms-settings:defaultapps?{param}={Uri.EscapeDataString(RegisteredName)}");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Launch("ms-settings:defaultapps");
        }
    }

    private static void Launch(string uri) => Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });

    /// <summary>The exe in a command like "C:\…\DogBrowser.exe" "%1".</summary>
    private static string? ExeFromCommand(string command) => LaunchArgs.Split(command).FirstOrDefault();

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
