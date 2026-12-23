using System.Diagnostics;
using System.Net;

namespace DogBrowser.Adblock.Tests;

public class AdblockEngineTests
{
    private const string Rules = """
        ||ads.example.com^
        @@||ads.example.com/allowed.js
        ||tracker.example.net^$third-party
        example.org##.banner-ad
        ##.sponsored-box
        example.org##+js(set-constant, adsEnabled, false)
        ||cdn.example.com/ad.js$script,redirect=noopjs
        """;

    [Fact]
    public void Blocks_allows_and_respects_exceptions()
    {
        using var e = AdblockEngine.FromRules(Rules);
        Assert.Equal(BlockDecision.Block, e.Check("https://ads.example.com/x.js", "https://example.org/", "script").Decision);
        Assert.Equal(BlockDecision.Allow, e.Check("https://ads.example.com/allowed.js", "https://example.org/", "script").Decision);
        Assert.Equal(BlockDecision.Allow, e.Check("https://example.org/app.js", "https://example.org/", "script").Decision);
    }

    [Fact]
    public void Third_party_option_uses_source_url()
    {
        using var e = AdblockEngine.FromRules(Rules);
        Assert.True(e.Check("https://tracker.example.net/p.gif", "https://example.org/", "image").ShouldBlock);
        Assert.False(e.Check("https://tracker.example.net/p.gif", "https://www.example.net/", "image").ShouldBlock);
    }

    [Fact]
    public void Cosmetic_and_scriptlets_with_resources()
    {
        using var e = AdblockEngine.FromRules(Rules);
        var resources = """
            [{"name":"set-constant.js","aliases":["set.js"],"kind":{"mime":"application/javascript"},"content":"ZnVuY3Rpb24gc2V0Q29uc3RhbnQoKSB7fQ=="},
             {"name":"noop.js","aliases":["noopjs"],"kind":{"mime":"application/javascript"},"content":"KGZ1bmN0aW9uKCkgewp9KSgpOw=="}]
            """;
        Assert.True(e.UseResources(resources));
        Assert.False(e.UseResources("not json"));

        var c = e.GetCosmeticResources("https://example.org/page");
        Assert.Contains(".banner-ad", c.HideSelectors);
        Assert.Contains("setConstant", c.InjectedScript);
        Assert.Empty(e.GetCosmeticResources("https://other.com/").HideSelectors);

        var r = e.Check("https://cdn.example.com/ad.js", "https://example.org/", "script");
        Assert.Equal(BlockDecision.Redirect, r.Decision);
        Assert.StartsWith("data:application/javascript;base64,", r.RedirectDataUrl);
    }

    [Fact]
    public void Generic_class_selectors()
    {
        using var e = AdblockEngine.FromRules(Rules);
        Assert.Equal([".sponsored-box"], e.GetHiddenClassIdSelectors(["sponsored-box", "article"], [], []));
    }

    [Fact]
    public void Serialized_engine_round_trips()
    {
        using var e = AdblockEngine.FromRules(Rules);
        var bytes = e.Serialize();
        using var e2 = AdblockEngine.Deserialize(bytes)!;
        Assert.True(e2.Check("https://ads.example.com/x.js", "https://example.org/", "script").ShouldBlock);
        Assert.Null(AdblockEngine.Deserialize([1, 2, 3, 4]));
    }

    [Theory]
    [InlineData("Script", "script")]
    [InlineData("XmlHttpRequest", "xmlhttprequest")]
    [InlineData("Fetch", "xmlhttprequest")]
    [InlineData("Document", "document")]
    [InlineData("Whatever", "other")]
    public void Maps_webview2_contexts(string ctx, string expected) => Assert.Equal(expected, RequestTypes.FromWebView2Context(ctx));

    [Fact]
    public async Task Service_downloads_compiles_caches_and_reloads_without_network()
    {
        var dir = Directory.CreateTempSubdirectory("dogblock-").FullName;
        try
        {
            var lists = new[] { new FilterListSource("test", "Test", "https://lists.test/a.txt", "https://mirror.test/a.txt", "x") };
            var handler = new FakeHandler(req => req.RequestUri!.Host == "mirror.test" ? Rules : null);
            using (var svc = new AdblockService(dir, lists, new HttpClient(handler)))
            {
                await svc.StartAsync(TestContext.Current.CancellationToken);
                Assert.NotNull(svc.Engine);
                Assert.True(svc.Check("https://ads.example.com/x.js", "https://example.org/", "script").ShouldBlock);
                svc.Enabled = false;
                Assert.False(svc.Check("https://ads.example.com/x.js", "https://example.org/", "script").ShouldBlock);
            }
            Assert.Contains(handler.Requests, u => u.Host == "lists.test"); // primary tried first

            // Offline: everything fails, the cached engine still loads and is fresh, so no refresh.
            var offline = new FakeHandler(_ => null);
            using var svc2 = new AdblockService(dir, lists, new HttpClient(offline));
            await svc2.StartAsync(TestContext.Current.CancellationToken);
            Assert.True(svc2.Check("https://ads.example.com/x.js", "https://example.org/", "script").ShouldBlock);
            Assert.DoesNotContain(offline.Requests, u => u.Host.EndsWith(".test"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Redirect_bodies_come_with_the_app_and_what_older_versions_downloaded_is_gone()
    {
        static string Noop(string body) =>
            $$"""[{"name":"noop.js","aliases":["noopjs"],"kind":{"mime":"application/javascript"},"content":"{{Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(body))}}"}]""";
        var root = Directory.CreateTempSubdirectory("dogblock-").FullName;
        try
        {
            var app = Directory.CreateDirectory(Path.Combine(root, "app")).FullName;
            var cache = Directory.CreateDirectory(Path.Combine(root, "cache")).FullName;
            File.WriteAllText(Path.Combine(app, AdblockService.ScriptletsFile), Noop("shipped"));
            var stale = Path.Combine(cache, "resources.json");
            File.WriteAllText(stale, Noop("downloaded"));

            var lists = new[] { new FilterListSource("test", "Test", "https://lists.test/a.txt", null, "x") };
            var handler = new FakeHandler(_ => Rules);
            using var svc = new AdblockService(cache, lists, new HttpClient(handler)) { BundledDir = app };
            await svc.StartAsync(TestContext.Current.CancellationToken);

            var r = svc.Check("https://cdn.example.com/ad.js", "https://example.org/", "script");
            Assert.Equal(BlockDecision.Redirect, r.Decision);
            Assert.EndsWith(Convert.ToBase64String("shipped"u8), r.RedirectDataUrl);
            Assert.Equal(["https://lists.test/a.txt"], handler.Requests.Select(u => u.ToString()));
            Assert.False(File.Exists(stale));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Real-list benchmark. Runs only when DOG_LISTS_DIR points at a folder with
    /// easylist.txt, easyprivacy.txt and filters.txt (CI downloads them).
    /// </summary>
    [Fact]
    public void Real_lists_meet_the_one_millisecond_target()
    {
        var dir = Environment.GetEnvironmentVariable("DOG_LISTS_DIR");
        Assert.SkipWhen(string.IsNullOrEmpty(dir) || !File.Exists(Path.Combine(dir, "easylist.txt")), "DOG_LISTS_DIR not set");
        string[] Read(params string[] files) => files.Select(f => Path.Combine(dir!, f)).Where(File.Exists).Select(File.ReadAllText).ToArray();
        var sw = Stopwatch.StartNew();
        using var e = AdblockEngine.FromRules(Read("easylist.txt", "easyprivacy.txt"), Read("filters.txt", "quick-fixes.txt"));
        var compile = sw.Elapsed;
        var hasScriptlets = File.Exists(Path.Combine(dir!, "scriptlets.json"));
        if (hasScriptlets)
        {
            var resources = File.ReadAllText(Path.Combine(dir!, "scriptlets.json"));
            Assert.True(e.UseResources(resources));
            // uBlock Origin's redirect bodies are in the file too, by name and by alias.
            using var r = AdblockEngine.FromRules("||a.example^$script,redirect=noopjs\n||b.example^$image,redirect=1x1.gif");
            Assert.True(r.UseResources(resources));
            Assert.StartsWith("data:application/javascript", r.Check("https://a.example/x.js", "https://example.org/", "script").RedirectDataUrl);
            Assert.StartsWith("data:image/gif", r.Check("https://b.example/x.gif", "https://example.org/", "image").RedirectDataUrl);
        }

        var requests = new (string Url, string Type)[]
        {
            ("https://pagead2.googlesyndication.com/pagead/js/adsbygoogle.js", "script"),
            ("https://www.google-analytics.com/analytics.js", "script"),
            ("https://securepubads.g.doubleclick.net/tag/js/gpt.js", "script"),
            ("https://www.youtube.com/s/player/abc/player_ias.vflset/en_US/base.js", "script"),
            ("https://i.ytimg.com/vi/abc/hqdefault.jpg", "image"),
            ("https://mail.google.com/mail/u/0/?ui=2", "xmlhttprequest"),
            ("https://claude.ai/api/organizations", "xmlhttprequest"),
            ("https://app.fastmail.com/jmap/api/", "xmlhttprequest"),
        };
        Assert.True(e.Check(requests[0].Url, "https://news.example.com/", "script").ShouldBlock);
        Assert.True(e.Check(requests[1].Url, "https://news.example.com/", "script").ShouldBlock);
        Assert.False(e.Check(requests[4].Url, "https://www.youtube.com/", "image").ShouldBlock);
        Assert.False(e.Check(requests[6].Url, "https://claude.ai/", "xmlhttprequest").ShouldBlock);

        const int rounds = 2000;
        sw.Restart();
        for (var i = 0; i < rounds; i++)
            foreach (var (url, type) in requests)
                e.Check(url, "https://www.youtube.com/", type);
        var perRequest = sw.Elapsed / (rounds * requests.Length);

        var yt = e.GetCosmeticResources("https://www.youtube.com/watch?v=x");
        var summary = $"compile={compile.TotalMilliseconds:F0}ms perRequest={perRequest.TotalMicroseconds:F1}µs ytSelectors={yt.HideSelectors.Count} ytScriptletBytes={yt.InjectedScript.Length}";
        TestContext.Current.SendDiagnosticMessage(summary);
        if (Environment.GetEnvironmentVariable("DOG_BENCH_OUT") is { Length: > 0 } outFile)
            File.WriteAllText(outFile, summary);
        Assert.True(perRequest < TimeSpan.FromMilliseconds(1), $"per request {perRequest.TotalMicroseconds} µs");
        Assert.NotEmpty(yt.HideSelectors);
        if (hasScriptlets)
            Assert.Contains("try {", yt.InjectedScript); // uBlock's YouTube scriptlets resolve
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, string?> respond) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!);
            var body = respond(request);
            return Task.FromResult(body is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }
}
