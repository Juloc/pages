using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Pages.Proxy;

namespace Pages.Tests;

/// <summary>The client over HTTP against the stand-in: the paths and bodies, the key, the kinds of trouble, the caps; the settings checks; the texts the page needs.</summary>
public sealed class ProxyClientTests
{
    private readonly FakeProxy _proxy = new();
    private readonly FakeConfig _config = FakeConfig.Active();
    private HttpProxyClient Client => _proxy.Client(_config);
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task Every_call_goes_to_its_path_with_its_body_and_the_bearer_key_and_nothing_else()
    {
        var put = await Client.PutAsync("blog.example.com", Ct);
        Assert.Equal("asked", put.Value!.State);
        Assert.Equal("asked", (await Client.PutAsync("blog.example.com", Ct)).Value!.State);              // the same ask again: the same answer
        Assert.Equal("asked", (await Client.GetAsync("blog.example.com", Ct)).Value!.State);
        Assert.Single((await Client.ListAsync(Ct)).Value!);
        var grant = (await Client.GrantAsync(Ct)).Value!;
        Assert.Equal(("Pages", 5, 1), (grant.Label, grant.Max, grant.Used));
        Assert.Equal("removing", (await Client.DeleteAsync("blog.example.com", Ct)).Value!.State);
        Assert.Equal(ProxyOutcome.Ok, (await Client.GetAsync("nothing.example.com", Ct)).Outcome);
        Assert.Null((await Client.GetAsync("nothing.example.com", Ct)).Value);                            // 404: not ours or gone
        Assert.Null((await Client.DeleteAsync("nothing.example.com", Ct)).Value);                         // 204

        var seen = _proxy.Requests.Select(r => $"{r.Method} {r.Path}").ToArray();
        Assert.Equal(new[]
        {
            "PUT /api/apps/v1/routes/blog.example.com", "PUT /api/apps/v1/routes/blog.example.com", "GET /api/apps/v1/routes/blog.example.com", "GET /api/apps/v1/routes",
            "GET /api/apps/v1/grant", "DELETE /api/apps/v1/routes/blog.example.com", "GET /api/apps/v1/routes/nothing.example.com", "GET /api/apps/v1/routes/nothing.example.com",
            "DELETE /api/apps/v1/routes/nothing.example.com",
        }, seen);
        Assert.All(_proxy.Requests, r => Assert.Equal("Bearer " + FakeProxy.Key, r.Authorization));
        Assert.All(_proxy.Requests.Where(r => r.Method == "PUT"), r => Assert.Equal("{\"protected\":false}", r.Body));   // the grant is public: always false
        Assert.All(_proxy.Requests.Where(r => r.Method != "PUT"), r => Assert.Null(r.Body));
    }

    [Fact]
    public async Task The_kinds_of_trouble_are_told_apart()
    {
        _proxy.Always = _ => FakeProxy.Status(401);
        Assert.Equal(ProxyOutcome.Unauthorized, (await Client.ListAsync(Ct)).Outcome);
        _proxy.Always = _ => FakeProxy.Status(429, 7);
        var limited = await Client.PutAsync("a.example.com", Ct);
        Assert.Equal((ProxyOutcome.RateLimited, TimeSpan.FromSeconds(7)), (limited.Outcome, limited.RetryAfter));
        _proxy.Always = _ => FakeProxy.Status(429);
        Assert.Equal(TimeSpan.FromSeconds(60), (await Client.PutAsync("a.example.com", Ct)).RetryAfter);        // none given: a minute
        foreach (var code in new[] { 500, 502, 503, 302, 403 })
        {
            _proxy.Always = _ => FakeProxy.Status(code);
            Assert.Equal(ProxyOutcome.Unreachable, (await Client.ListAsync(Ct)).Outcome);
        }
        _proxy.Always = _ => throw new HttpRequestException("no route to host");
        Assert.Equal(ProxyOutcome.Unreachable, (await Client.ListAsync(Ct)).Outcome);
        _proxy.Always = _ => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"state\":\"refused\",\"reason\":\"invalid_host\"}", Encoding.UTF8, "application/json") };
        var bad = await Client.PutAsync("a.example.com", Ct);
        Assert.Equal((ProxyOutcome.Invalid, "invalid_host"), (bad.Outcome, bad.Reason));
        // a 200 that is not what the contract says is "cannot be used", not a crash
        _proxy.Always = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>hello</html>") };
        Assert.Equal(ProxyOutcome.Unreachable, (await Client.ListAsync(Ct)).Outcome);
    }

    [Fact]
    public async Task An_answer_larger_than_64_KB_is_not_read()
    {
        _proxy.Always = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[" + new string(' ', HttpProxyClient.MaxBody) + "]") };
        Assert.Equal(ProxyOutcome.Unreachable, (await Client.ListAsync(Ct)).Outcome);
    }

    [Fact]
    public async Task A_refusal_is_an_answer_and_not_trouble()
    {
        _proxy.Refuse["blog.example.com"] = "name_unavailable";
        var r = await Client.PutAsync("blog.example.com", Ct);
        Assert.Equal(ProxyOutcome.Ok, r.Outcome);
        Assert.Equal(("refused", "name_unavailable"), (r.Value!.State, r.Value.Reason));
    }

    [Fact]
    public async Task The_key_is_not_in_any_log_line()
    {
        var log = new Capture();
        var client = new HttpProxyClient(new HttpClient(_proxy), _config, log);
        _proxy.Always = _ => throw new HttpRequestException("failed for " + FakeProxy.Key);        // even an exception that quotes it must not leak
        await client.ListAsync(Ct);
        _proxy.Always = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("nonsense") };
        await client.ListAsync(Ct);
        Assert.NotEmpty(log.Lines);
        Assert.DoesNotContain(log.Lines, l => l.Contains("s3cret") || l.Contains("cdy_"));
    }

    private sealed class Capture : Microsoft.Extensions.Logging.ILogger<HttpProxyClient>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Add(formatter(state, exception) + (exception?.ToString() ?? ""));
    }

    [Theory]
    [InlineData("http://caddy-app:8080/api/apps/v1", "http://caddy-app:8080/api/apps/v1")]
    [InlineData("https://proxy.example.com/api/apps/v1/", "https://proxy.example.com/api/apps/v1")]
    [InlineData("  http://localhost:8080  ", "http://localhost:8080")]
    [InlineData("ftp://proxy.example.com/", null)]
    [InlineData("http://user:pw@proxy.example.com/api", null)]
    [InlineData("http://proxy.example.com/api?x=1", null)]
    [InlineData("http://proxy.example.com/api#top", null)]
    [InlineData("proxy.example.com", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("", null)]
    public void The_address_is_http_or_https_without_user_info_query_or_fragment(string input, string? expected) => Assert.Equal(expected, ProxyUrl.Normalize(input));

    [Theory]
    [InlineData("cdy_0123456789_s3cretsecretsecretsecret", "cdy_0123456789")]
    [InlineData("cdy_ab12cd_abc_def-ghi", "cdy_ab12cd")]
    [InlineData("xyz_0123456789_secret", null)]
    [InlineData("cdy_0123456789", null)]
    [InlineData("cdy_0123456789_se cret", null)]
    [InlineData("cdy__secretsecret", null)]
    public void A_key_has_the_shape_and_shows_only_its_id(string key, string? id) => Assert.Equal(id, ProxyKeys.IdOf(key));

    // ---- the texts: every state and every reason has a text in both languages (I18N-01) ----

    private static string Wwwroot
    {
        get
        {
            var dir = AppContext.BaseDirectory;
            while (dir is not null && !File.Exists(Path.Combine(dir, "Pages.slnx"))) dir = Path.GetDirectoryName(dir);
            return Path.Combine(dir!, "src", "Pages", "wwwroot");
        }
    }

    private static HashSet<string> Keys(string file) => Regex.Matches(File.ReadAllText(Path.Combine(Wwwroot, "i18n", file)), @"^\s*'([^']+)':", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToHashSet();

    private static readonly string[] States = ["none", "asked", "cert_pending", "active", "refused", "removing"];
    private static readonly string[] Reasons = ["not_in_grant", "name_not_allowed", "name_unavailable", "invalid_host", "mode_not_allowed", "limit_reached", "grant_disabled", "domain_disabled", "removed_by_owner", "apply_failed", "blocked_by_drift"];

    [Fact]
    public void Every_state_and_every_reason_of_the_contract_has_a_chip_a_line_and_a_text_in_german_and_english()
    {
        var de = Keys("de.js"); var en = Keys("en.js");
        var needed = States.SelectMany(s => new[] { "sites.route." + s, "sites.route.line." + s })
            .Concat(Reasons.Select(r => "sites.route.reason." + r)).Concat(["sites.route.reason.unknown", "sites.route.ask", "sites.route.check", "sites.route.trouble.busy", "sites.route.trouble.key", "sites.route.trouble.unreachable", "sites.route.trouble.unreachableNever", "sites.route.trouble.stopped", "sites.route.certUntil"]).ToList();
        Assert.All(needed, k => { Assert.Contains(k, de); Assert.Contains(k, en); });
        Assert.Equal(de.OrderBy(x => x), en.OrderBy(x => x));                                              // the two files have the same keys
        // the page builds these keys from the state and the reason, so the names must not drift
        var js = File.ReadAllText(Path.Combine(Wwwroot, "app.js"));
        Assert.Contains("'sites.route.line.' + state", js);
        Assert.Contains("'sites.route.reason.' + (REASON_ALIAS[code] || code)", js);
        Assert.All(States, s => Assert.Matches($@"\b{s}:\s*'", js[js.IndexOf("const ROUTE_CHIP")..js.IndexOf("const REASON_ALIAS")]));
        // the old names for "name not free" show the same text
        Assert.All(new[] { "host_taken", "name_taken", "name_reserved" }, a => Assert.Contains($"{a}: 'name_unavailable'", js));
    }

    [Fact]
    public void The_text_for_a_name_that_is_not_free_is_the_one_the_owner_decided()
    {
        Assert.Contains("'sites.route.reason.name_unavailable': 'Dieser Name ist beim Proxy nicht frei, wähle einen anderen.'", File.ReadAllText(Path.Combine(Wwwroot, "i18n", "de.js")));
    }
}
