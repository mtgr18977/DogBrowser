using System.Net;
using System.Runtime.InteropServices;
using DogBrowser.Core.Updates;

namespace DogBrowser.Core.Tests;

public class UpdateCheckerTests
{
    private const string Release = """
        {
          "tag_name": "v0.1.45",
          "html_url": "https://github.com/mtgr18977/DogBrowser/releases/tag/v0.1.45",
          "draft": false,
          "prerelease": false,
          "assets": [
            { "name": "DogBrowser-win-x64.zip", "size": 10, "browser_download_url": "https://github.com/mtgr18977/DogBrowser/releases/download/v0.1.45/DogBrowser-win-x64.zip" },
            { "name": "DogBrowser-Setup-0.1.45-arm64.exe", "size": 200, "browser_download_url": "https://github.com/mtgr18977/DogBrowser/releases/download/v0.1.45/DogBrowser-Setup-0.1.45-arm64.exe" },
            { "name": "DogBrowser-Setup-0.1.45-x64.exe", "size": 100, "digest": "sha256:cd00e292c5970d3c5e2f0ffa5171e555bc46bfc4faddfb4a418b6840b86e79a3", "browser_download_url": "https://github.com/mtgr18977/DogBrowser/releases/download/v0.1.45/DogBrowser-Setup-0.1.45-x64.exe" }
          ]
        }
        """;

    [Fact]
    public void Newer_release_picks_the_installer_for_this_architecture()
    {
        var x64 = UpdateChecker.Parse(Release, new Version(0, 1, 38), Architecture.X64);
        Assert.NotNull(x64);
        Assert.Equal(new Version(0, 1, 45), x64.Version);
        Assert.Equal("DogBrowser-Setup-0.1.45-x64.exe", x64.InstallerName);
        Assert.Equal(100, x64.InstallerSize);
        Assert.Equal("cd00e292c5970d3c5e2f0ffa5171e555bc46bfc4faddfb4a418b6840b86e79a3", x64.Sha256);
        Assert.Null(arm64Sha());

        static string? arm64Sha() => UpdateChecker.Parse(Release, new Version(0, 1, 38), Architecture.Arm64)!.Sha256;

        var arm = UpdateChecker.Parse(Release, new Version(0, 1, 38), Architecture.Arm64);
        Assert.Equal("DogBrowser-Setup-0.1.45-arm64.exe", arm!.InstallerName);
    }

    [Theory]
    [InlineData("0.1.45")]
    [InlineData("0.1.46")]
    [InlineData("0.1.45.0")]
    public void Same_or_older_release_is_not_an_update(string current)
    {
        Assert.Null(UpdateChecker.Parse(Release, Version.Parse(current), Architecture.X64));
    }

    [Fact]
    public void Prereleases_and_foreign_download_hosts_are_ignored()
    {
        Assert.Null(UpdateChecker.Parse(Release.Replace("\"prerelease\": false", "\"prerelease\": true"), new Version(0, 1, 0), Architecture.X64));
        var foreign = Release.Replace("https://github.com/mtgr18977/DogBrowser/releases/download/v0.1.45/DogBrowser-Setup-0.1.45-x64.exe", "https://evil.example/setup-x64.exe");
        Assert.Null(UpdateChecker.Parse(foreign, new Version(0, 1, 0), Architecture.X64));
    }

    [Theory]
    [InlineData("v0.1.45", "0.1.45")]
    [InlineData("1.2", "1.2")]
    [InlineData("build-12", null)]
    [InlineData("v1.2.3-beta", null)]
    public void Parses_version_tags(string tag, string? expected)
    {
        Assert.Equal(expected is null ? null : Version.Parse(expected), UpdateChecker.ParseVersion(tag));
    }

    [Fact]
    public void Checks_at_most_once_per_interval()
    {
        var now = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        Assert.True(UpdateChecker.IsDue(null, now, TimeSpan.FromDays(1)));
        Assert.False(UpdateChecker.IsDue(now.AddHours(-3).ToString("O"), now, TimeSpan.FromDays(1)));
        Assert.True(UpdateChecker.IsDue(now.AddDays(-2).ToString("O"), now, TimeSpan.FromDays(1)));
    }

    [Fact]
    public async Task Check_and_download_over_http()
    {
        var payload = new byte[100];
        var handler = new StubHandler(req => req.RequestUri!.Host == "api.github.com"
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Release) }
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) });
        var checker = new UpdateChecker(new HttpClient(handler));

        var update = await checker.CheckAsync(new Version(0, 1, 38), Architecture.X64, TestContext.Current.CancellationToken);
        Assert.NotNull(update);
        Assert.Contains("DogBrowser/", handler.UserAgents[0]);

        var dir = Directory.CreateTempSubdirectory("dog-upd-");
        try
        {
            var path = await checker.DownloadAsync(update, dir.FullName, ct: TestContext.Current.CancellationToken);
            Assert.Equal(100, new FileInfo(path).Length);

            var shortUpdate = update with { InstallerSize = 999 };
            await Assert.ThrowsAsync<InvalidDataException>(() => checker.DownloadAsync(shortUpdate, dir.FullName, ct: TestContext.Current.CancellationToken));

            // Same size, different bytes than GitHub published: never handed to the caller to run.
            var tampered = update with { Sha256 = new string('a', 64) };
            await Assert.ThrowsAsync<InvalidDataException>(() => checker.DownloadAsync(tampered, dir.FullName, ct: TestContext.Current.CancellationToken));

            // No digest from GitHub: nothing to check against, so nothing to run.
            tampered = update with { Sha256 = null };
            await Assert.ThrowsAsync<InvalidDataException>(() => checker.DownloadAsync(tampered, dir.FullName, ct: TestContext.Current.CancellationToken));

            // A name with folders in it stays inside the download folder.
            var sneaky = update with { InstallerName = @"..\..\DogBrowser-Setup-9-x64.exe" };
            var inside = await checker.DownloadAsync(sneaky, dir.FullName, ct: TestContext.Current.CancellationToken);
            Assert.Equal(dir.FullName, Path.GetDirectoryName(inside));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task No_release_yet_is_not_an_error()
    {
        var checker = new UpdateChecker(new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound))));
        Assert.Null(await checker.CheckAsync(new Version(0, 1, 0), Architecture.X64, TestContext.Current.CancellationToken));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> UserAgents { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            UserAgents.Add(request.Headers.UserAgent.ToString());
            return Task.FromResult(respond(request));
        }
    }
}
