using System.Net;
using System.Text;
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
        Assert.Single((await Client.ListAsync(Ct)).Value!);
        var grant = (await Client.GrantAsync(Ct)).Value!;
        Assert.Equal(("Pages", 5, 1), (grant.Label, grant.Max, grant.Used));
        Assert.Equal("removing", (await Client.DeleteAsync("blog.example.com", Ct)).Value!.State);
        Assert.Null((await Client.DeleteAsync("nothing.example.com", Ct)).Value);                         // 204

        var seen = _proxy.Requests.Select(r => $"{r.Method} {r.Path}").ToArray();
        Assert.Equal(new[]
        {
            "PUT /api/apps/v1/routes/blog.example.com", "PUT /api/apps/v1/routes/blog.example.com", "GET /api/apps/v1/routes",
            "GET /api/apps/v1/grant", "DELETE /api/apps/v1/routes/blog.example.com",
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
    public async Task A_list_of_100_KB_is_read_and_one_over_the_list_cap_is_told_apart_from_unreachable()
    {
        var pad = new string(' ', 100 * 1024);
        _proxy.Always = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[" + pad + "]") };
        var big = await Client.ListAsync(Ct);
        Assert.Equal(ProxyOutcome.Ok, big.Outcome);
        Assert.Empty(big.Value!);
        _proxy.Always = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[" + new string(' ', HttpProxyClient.MaxListBody) + "]") };
        Assert.Equal(ProxyOutcome.TooLarge, (await Client.ListAsync(Ct)).Outcome);
        // the other calls keep 64 KB
        _proxy.Always = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{" + new string(' ', HttpProxyClient.MaxBody) + "}") };
        Assert.Equal(ProxyOutcome.TooLarge, (await Client.PutAsync("a.example.com", Ct)).Outcome);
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
}
