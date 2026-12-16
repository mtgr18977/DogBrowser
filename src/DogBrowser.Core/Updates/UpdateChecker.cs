using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DogBrowser.Core.Updates;

/// <summary>A newer Dog Browser on GitHub Releases, with the installer for this computer.</summary>
/// <param name="Sha256">The installer's SHA-256 (lowercase hex) as GitHub computed it on upload, when the API gave one.</param>
public sealed record UpdateInfo(Version Version, string Tag, string InstallerUrl, string InstallerName, long InstallerSize, string ReleaseUrl, string? Sha256 = null);

/// <summary>
/// Asks GitHub for the latest release and downloads its installer. The only data sent is a
/// plain request to api.github.com (no identifiers); GitHub sees the IP address, as with any site.
/// </summary>
public sealed partial class UpdateChecker(HttpClient http, string repository = UpdateChecker.DefaultRepository)
{
    public const string DefaultRepository = "mtgr18977/DogBrowser";

    public static string LatestReleaseApi(string repository) => $"https://api.github.com/repos/{repository}/releases/latest";

    /// <summary>Returns the update when the latest release is newer than <paramref name="current"/>, otherwise null.</summary>
    public async Task<UpdateInfo?> CheckAsync(Version current, Architecture arch, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApi(repository));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("DogBrowser", current.ToString(3)));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null; // no release yet
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return Parse(json, current, arch);
    }

    /// <summary>Reads a GitHub "latest release" response. Public for tests.</summary>
    public static UpdateInfo? Parse(string json, Version current, Architecture arch)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("draft", out var draft) && draft.GetBoolean())
            return null;
        if (root.TryGetProperty("prerelease", out var pre) && pre.GetBoolean())
            return null;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (ParseVersion(tag) is not { } latest || Normalize(latest) <= Normalize(current))
            return null;

        var suffix = arch == Architecture.Arm64 ? "-arm64.exe" : "-x64.exe";
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            var name = Path.GetFileName(asset.GetProperty("name").GetString() ?? "");
            if (!name.StartsWith("DogBrowser-Setup-", StringComparison.OrdinalIgnoreCase) ||
                !name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                continue;
            var url = asset.GetProperty("browser_download_url").GetString() ?? "";
            if (!url.StartsWith("https://github.com/", StringComparison.Ordinal))
                continue;
            return new UpdateInfo(latest, tag, url, name, asset.GetProperty("size").GetInt64(),
                root.TryGetProperty("html_url", out var html) ? html.GetString() ?? "" : "",
                Sha256Of(asset));
        }
        return null; // release without an installer for this architecture
    }

    /// <summary>GitHub's "digest": "sha256:&lt;hex&gt;" on a release asset. Null when absent or not SHA-256.</summary>
    private static string? Sha256Of(JsonElement asset)
    {
        if (!asset.TryGetProperty("digest", out var d) || d.ValueKind != JsonValueKind.String)
            return null;
        var value = d.GetString() ?? "";
        const string prefix = "sha256:";
        if (!value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return null;
        var hex = value[prefix.Length..].ToLowerInvariant();
        return hex.Length == 64 && hex.All(Uri.IsHexDigit) ? hex : null;
    }

    /// <summary>"v0.1.42" → 0.1.42. Null for tags that are not versions.</summary>
    public static Version? ParseVersion(string tag)
    {
        var m = VersionTag().Match(tag);
        return m.Success && Version.TryParse(m.Groups[1].Value, out var v) ? v : null;
    }

    private static Version Normalize(Version v) => new(v.Major, Math.Max(v.Minor, 0), Math.Max(v.Build, 0));

    /// <summary>Downloads the installer to <paramref name="directory"/> and checks its size. Returns the file path.</summary>
    public async Task<string> DownloadAsync(UpdateInfo update, string directory, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(directory);
        var name = Path.GetFileName(update.InstallerName);
        if (name.Length == 0)
            throw new InvalidDataException("Nome de instalador inválido.");
        var path = Path.Combine(directory, name);
        var temp = path + ".part";
        string actualSha256;
        using (var response = await http.GetAsync(update.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var target = File.Create(temp);
            using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                hash.AppendData(buffer, 0, read);
                total += read;
                if (update.InstallerSize > 0)
                    progress?.Report((double)total / update.InstallerSize);
            }
            actualSha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
        }
        if (update.InstallerSize > 0 && new FileInfo(temp).Length != update.InstallerSize)
        {
            File.Delete(temp);
            throw new InvalidDataException("O download do instalador veio incompleto.");
        }
        // The setup runs with the user's rights: never run a file that is not the one GitHub published.
        // GitHub gives a digest for every asset; a release without one is not installed.
        if (update.Sha256 is not { } expected || !string.Equals(expected, actualSha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(temp);
            throw new InvalidDataException("Não foi possível conferir o instalador baixado com o publicado no GitHub (SHA-256).");
        }
        File.Move(temp, path, overwrite: true);
        return path;
    }

    /// <summary>True when the last check is older than <paramref name="interval"/> (or never happened).</summary>
    public static bool IsDue(string? lastCheck, DateTimeOffset now, TimeSpan interval) =>
        !DateTimeOffset.TryParse(lastCheck, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var last)
        || now - last >= interval;

    [GeneratedRegex(@"^v?(\d+\.\d+(?:\.\d+)?)$")]
    private static partial Regex VersionTag();
}
