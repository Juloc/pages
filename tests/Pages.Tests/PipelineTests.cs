using Microsoft.AspNetCore.Builder;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Pages.Tests;

/// <summary>
/// The whole app in memory with a real database: the port split, a published and a draft site, the preview, and what the app port does with the names of
/// sites. The test server has no ports, so a filter at the very start of the pipeline sets the local port of each request from the header X-Test-Port
/// (8080 the app, 8081 the sites, anything else). Needs PAGES_TEST_DB (scripts/test.sh starts a throwaway PostgreSQL); without it the tests are skipped.
/// </summary>
public sealed partial class PipelineTests : IAsyncLifetime
{
    private static string? Admin => Environment.GetEnvironmentVariable("PAGES_TEST_DB");
    private static readonly string Key = Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray());
    private const string Setup = "TEST-CODE-0000";

    private readonly string _schema = "t_" + Guid.NewGuid().ToString("N");
    private readonly string _data = Path.Combine(Path.GetTempPath(), "pages-pipeline-" + Guid.NewGuid().ToString("N"));
    private App _app = null!;
    private HttpClient _http = null!;
    private string _cookie = "";

    private readonly FakeProxy _proxy = new();

    private sealed class App(string connection, string data, FakeProxy proxy) : WebApplicationFactory<PagesProgram>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("BASE_DB", connection);
            builder.UseSetting("BASE_SETUP_CODE", Setup);
            builder.UseSetting("BASE_SECRET_KEY", Key);
            builder.UseSetting("BASE_DATA", data);
            builder.ConfigureServices(s =>
            {
                s.AddTransient<IStartupFilter, PortFilter>();
                // the proxy app is the stand-in; the background job is left out, the tests step the engine themselves (no race with a timer)
                s.AddSingleton<Pages.Proxy.IProxyClient>(sp => proxy.Client(sp.GetRequiredService<Pages.Proxy.IProxyConfigSource>()));
                foreach (var d in s.Where(d => d.ImplementationType == typeof(Pages.Proxy.RouteJob)).ToList()) s.Remove(d);
            });
        }
    }

    private sealed class PortFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((ctx, n) =>
            {
                ctx.Connection.RemoteIpAddress ??= IPAddress.Loopback;
                ctx.Connection.LocalPort = int.TryParse(ctx.Request.Headers["X-Test-Port"], out var port) ? port : 8080;
                return n(ctx);
            });
            next(app);
        };
    }

    public async ValueTask InitializeAsync()
    {
        Assert.SkipWhen(Admin is null, "PAGES_TEST_DB is not set (use scripts/test.sh)");
        await using (var admin = NpgsqlDataSource.Create(Admin!))
            await using (var cmd = admin.CreateCommand($"create schema {_schema}")) await cmd.ExecuteNonQueryAsync();
        var connection = new NpgsqlConnectionStringBuilder(Admin!) { SearchPath = _schema, MaxPoolSize = 20, ConnectionIdleLifetime = 15 }.ConnectionString;
        _app = new App(connection, _data, _proxy);
        _http = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false, AllowAutoRedirect = false, BaseAddress = new Uri("http://localhost") });

        // the first account, as the setup assistant does it over HTTP
        var begin = await Send(HttpMethod.Post, "/api/setup/begin", new { code = Setup, user = "tester", password = "correct horse battery" });
        Assert.Equal(HttpStatusCode.OK, begin.StatusCode);
        var secret = (await Json(begin)).GetProperty("secret").GetString()!;
        var totp = Totp.Hotp(Base32.Decode(secret), DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        var finish = await Send(HttpMethod.Post, "/api/setup/finish", new { code = Setup, user = "tester", totp });
        Assert.Equal(HttpStatusCode.OK, finish.StatusCode);
        _cookie = finish.Headers.GetValues("Set-Cookie").First().Split(';')[0];
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null) await _app.DisposeAsync();
        _http?.Dispose();
        try { Directory.Delete(_data, true); } catch { /* temp */ }
        if (Admin is not null)
        {
            await using var admin = NpgsqlDataSource.Create(Admin);
            await using var cmd = admin.CreateCommand($"drop schema if exists {_schema} cascade");
            await cmd.ExecuteNonQueryAsync();
        }
    }

    private Task<HttpResponseMessage> Send(HttpMethod method, string url, object? json = null, string? host = null, int port = 8080, bool signedIn = false, byte[]? raw = null, string? cookie = null)
    {
        var req = new HttpRequestMessage(method, url);
        if (json is not null) req.Content = JsonContent.Create(json);
        if (raw is not null) req.Content = new ByteArrayContent(raw);
        if (method != HttpMethod.Get && method != HttpMethod.Head) { req.Headers.Add("X-Base", "1"); req.Headers.Add("Origin", "http://localhost"); }
        req.Headers.Add("X-Test-Port", port.ToString());
        if (host is not null) req.Headers.Host = host;
        if (signedIn) req.Headers.Add("Cookie", _cookie);
        if (cookie is not null) req.Headers.Add("Cookie", cookie);
        return _http.SendAsync(req);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();
    private static async Task<string> Text(HttpResponseMessage r) => await r.Content.ReadAsStringAsync();

    private async Task<Guid> MakeSite(string name, string html)
    {
        var made = await Send(HttpMethod.Post, "/api/sites", new { name }, signedIn: true);
        Assert.Equal(HttpStatusCode.OK, made.StatusCode);
        var id = (await Json(made)).GetProperty("id").GetGuid();
        var put = await Send(HttpMethod.Put, $"/api/sites/{id}/files/index.html", raw: Encoding.UTF8.GetBytes(html), signedIn: true);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        return id;
    }

    [Fact(Skip = "rewritten in P1 (the 0.x JSON API is gone)")]
    public async Task The_fallback_switch_is_set_by_patch_carried_in_the_site_and_served_on_the_sites_port()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Put, "/api/pages-settings", new { domain = "example.com", previewHost = "preview.example.com" }, signedIn: true)).StatusCode);
        var id = await MakeSite("spa", "<h1>start</h1>");
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Post, $"/api/sites/{id}/publish", signedIn: true)).StatusCode);
        Assert.False((await Json(await Send(HttpMethod.Get, $"/api/sites/{id}", signedIn: true))).GetProperty("fallbackIndex").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, "/x/y", host: "spa.example.com", port: 8081)).StatusCode);
        var patched = await Send(HttpMethod.Patch, $"/api/sites/{id}", new { fallbackIndex = true }, signedIn: true);
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        Assert.True((await Json(patched)).GetProperty("fallbackIndex").GetBoolean());
        Assert.True((await Json(await Send(HttpMethod.Get, $"/api/sites/{id}", signedIn: true))).GetProperty("fallbackIndex").GetBoolean());
        var served = await Send(HttpMethod.Get, "/x/y", host: "spa.example.com", port: 8081);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal("<h1>start</h1>", await Text(served));
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, "/.hidden", host: "spa.example.com", port: 8081)).StatusCode);
        // another field in a PATCH leaves the switch alone
        await Send(HttpMethod.Patch, $"/api/sites/{id}", new { external = true }, signedIn: true);
        Assert.True((await Json(await Send(HttpMethod.Get, $"/api/sites/{id}", signedIn: true))).GetProperty("fallbackIndex").GetBoolean());
    }

    [Fact(Skip = "rewritten in P1 (the 0.x JSON API is gone)")]
    public async Task The_two_ports_a_published_site_a_draft_and_the_preview_through_the_whole_pipeline()
    {
        var settings = await Send(HttpMethod.Put, "/api/pages-settings", new { domain = "example.com", previewHost = "preview.example.com" }, signedIn: true);
        Assert.Equal(HttpStatusCode.NoContent, settings.StatusCode);
        var blog = await MakeSite("blog", "<h1>blog live</h1>");
        var secret = await MakeSite("secret", "<h1>SECRET DRAFT</h1>");
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Post, $"/api/sites/{blog}/publish", signedIn: true)).StatusCode);

        // a published site answers under its host on the sites port, and not under another host
        Assert.Equal("<h1>blog live</h1>", await Text(await Send(HttpMethod.Get, "/", host: "blog.example.com", port: 8081)));
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, "/", host: "other.example.com", port: 8081)).StatusCode);
        // a draft answers exactly like an unknown name
        var draft = await Send(HttpMethod.Get, "/", host: "secret.example.com", port: 8081);
        var unknown = await Send(HttpMethod.Get, "/", host: "nothing.example.com", port: 8081);
        Assert.Equal(HttpStatusCode.NotFound, draft.StatusCode);
        Assert.Equal(await Text(unknown), await Text(draft));
        Assert.False(draft.Headers.Contains("Set-Cookie"));

        // no app path on the sites port gets the app
        foreach (var path in new[] { "/api/health", "/api/sites", "/base/base.css", "/index.html", "/" })
        {
            var r = await Send(HttpMethod.Get, path, host: "localhost", port: 8081);
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
            Assert.Contains("Nothing here.", await Text(r));
        }
        // the sites port does not take the app's sign-in or anything that changes
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Send(HttpMethod.Post, "/api/sites", new { name = "x" }, host: "blog.example.com", port: 8081, signedIn: true)).StatusCode);
        var sites = await Send(HttpMethod.Get, "/api/sites", host: "blog.example.com", port: 8081, signedIn: true);
        Assert.Equal(HttpStatusCode.NotFound, sites.StatusCode);       // the session cookie means nothing there

        // on the app port: the app answers; the names of sites and the preview host are refused with 421; a site's files are not served
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "/api/health")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, "/api/sites")).StatusCode);
        Assert.Equal(HttpStatusCode.MisdirectedRequest, (await Send(HttpMethod.Get, "/", host: "blog.example.com")).StatusCode);
        Assert.Equal(HttpStatusCode.MisdirectedRequest, (await Send(HttpMethod.Get, "/", host: "secret.example.com")).StatusCode);
        Assert.Equal(HttpStatusCode.MisdirectedRequest, (await Send(HttpMethod.Get, "/", host: "preview.example.com")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "/", host: "app.example.com")).StatusCode);     // a name that is no site: the app
        Assert.DoesNotContain("blog live", await Text(await Send(HttpMethod.Get, "/", host: "app.example.com")));
        // any other port is nothing
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, "/api/health", port: 9999)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, "/", host: "blog.example.com", port: 0)).StatusCode);

        // the preview: no cookie, no draft; the link once; then the draft at the root, only on the preview host
        var none = await Send(HttpMethod.Get, "/", host: "preview.example.com", port: 8081);
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
        var link = await Send(HttpMethod.Post, $"/api/sites/{secret}/preview", signedIn: true);
        Assert.Equal(HttpStatusCode.OK, link.StatusCode);
        var url = new Uri((await Json(link)).GetProperty("url").GetString()!);
        Assert.Equal("preview.example.com", url.Host);
        var redeem = await Send(HttpMethod.Get, url.AbsolutePath, host: url.Host, port: 8081);
        Assert.Equal(HttpStatusCode.Found, redeem.StatusCode);
        var cookie = redeem.Headers.GetValues("Set-Cookie").First().Split(';')[0];
        Assert.StartsWith("__Host-preview=", cookie);
        Assert.Equal("<h1>SECRET DRAFT</h1>", await Text(await Send(HttpMethod.Get, "/", host: "preview.example.com", port: 8081, cookie: cookie)));
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, url.AbsolutePath, host: url.Host, port: 8081)).StatusCode);     // once
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, "/", host: "secret.example.com", port: 8081, cookie: cookie)).StatusCode);  // not under its own name
        Assert.Equal("<h1>blog live</h1>", await Text(await Send(HttpMethod.Get, "/", host: "blog.example.com", port: 8081, cookie: cookie)));        // the cookie means nothing there
        // an expired session is refused (aged in the database)
        await using (var admin = NpgsqlDataSource.Create(Admin!))
        {
            var conn = new NpgsqlConnectionStringBuilder(Admin!) { SearchPath = _schema }.ConnectionString;
            await using var db = NpgsqlDataSource.Create(conn);
            await using var cmd = db.CreateCommand("update previews set expires_at = now() - interval '1 minute'");
            await cmd.ExecuteNonQueryAsync();
        }
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, "/", host: "preview.example.com", port: 8081, cookie: cookie)).StatusCode);

        // the hand instruction names the container port until a target is set, then the target
        var route = await Json(await Send(HttpMethod.Get, $"/api/sites/{blog}/route", signedIn: true));
        Assert.Equal(8081, route.GetProperty("sitesPort").GetInt32());
        Assert.True(!route.TryGetProperty("sitesTarget", out var noTarget) || noTarget.ValueKind == System.Text.Json.JsonValueKind.Null);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Put, "/api/pages-settings", new { domain = "example.com", previewHost = "preview.example.com", sitesTarget = "server.example.com:8091" }, signedIn: true)).StatusCode);
        Assert.Equal("server.example.com:8091", (await Json(await Send(HttpMethod.Get, $"/api/sites/{blog}/route", signedIn: true))).GetProperty("sitesTarget").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, "/api/pages-settings", new { domain = "example.com", sitesTarget = "not a host!" }, signedIn: true)).StatusCode);

        // taking a site back is at once: the site answers 404 again
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Post, $"/api/sites/{blog}/unpublish", signedIn: true)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, "/", host: "blog.example.com", port: 8081)).StatusCode);
    }

    [Fact(Skip = "rewritten in P1 (the 0.x JSON API is gone)")]
    public async Task Limits_paths_and_the_role_of_the_api_hold_through_the_whole_pipeline()
    {
        var id = await MakeSite("probe", "<p>x</p>");
        // dot-files and ways out are refused, a file too large is refused (the guard answers before the handler)
        foreach (var bad in new[] { ".env", "a/.git/x", "..%2Fx", "a%5Cb" })
            Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, $"/api/sites/{id}/files/{bad}", raw: [1], signedIn: true)).StatusCode);
        var big = await Send(HttpMethod.Put, $"/api/sites/{id}/files/big.bin", raw: new byte[51 * 1024 * 1024], signedIn: true);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, big.StatusCode);
        // everything of the sites API needs a session
        foreach (var (m, u) in new[] { (HttpMethod.Get, "/api/sites"), (HttpMethod.Get, $"/api/sites/{id}/files"), (HttpMethod.Get, $"/api/sites/{id}/files/index.html"), (HttpMethod.Post, $"/api/sites/{id}/publish"), (HttpMethod.Post, $"/api/sites/{id}/preview"), (HttpMethod.Get, "/api/pages-settings") })
            Assert.Equal(HttpStatusCode.Unauthorized, (await Send(m, u)).StatusCode);
        // a file read back through the app is a download, never a page
        var read = await Send(HttpMethod.Get, $"/api/sites/{id}/files/index.html", signedIn: true);
        Assert.Equal("application/octet-stream", read.Content.Headers.ContentType?.MediaType);
        Assert.Contains("attachment", read.Content.Headers.ContentDisposition?.ToString());
    }

    [Fact(Skip = "rewritten in P1 (the 0.x JSON API is gone)")]
    public async Task The_app_describes_itself_and_the_accent_is_the_one_of_the_style_sheet()
    {
        var about = await Send(HttpMethod.Get, "/api/about");        // no session needed
        Assert.Equal(HttpStatusCode.OK, about.StatusCode);
        var j = await Json(about);
        Assert.Equal("pages", j.GetProperty("id").GetString());
        Assert.Equal("Pages", j.GetProperty("name").GetString());
        Assert.Equal("globe", j.GetProperty("icon").GetString());
        Assert.Equal("/", j.GetProperty("start").GetString());
        Assert.Equal(["admin"], j.GetProperty("roles").EnumerateArray().Select(r => r.GetProperty("key").GetString()).ToArray());
        Assert.Contains("static", j.GetProperty("description").GetProperty("en").GetString()!, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(j.GetProperty("description").GetProperty("de").GetString()));
        // the same number as --accent-hue in the style sheet (COLOR-01)
        var css = File.ReadAllText(Path.Combine(Root(), "src", "Pages", "wwwroot", "app.css"));
        var hue = int.Parse(System.Text.RegularExpressions.Regex.Match(css, @"--accent-hue:\s*(\d+)").Groups[1].Value);
        Assert.Equal(hue, j.GetProperty("accentHue").GetInt32());
        Assert.True(File.Exists(Path.Combine(Root(), "src", "Pages", "wwwroot", "icon.svg")));
    }

    private static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Pages.slnx"))) return d.FullName;
        throw new InvalidOperationException("Pages.slnx not found");
    }

    [Fact(Skip = "rewritten in P1 (the 0.x JSON API is gone)")]
    public async Task The_hub_may_frame_the_app_only_while_a_hub_is_connected_and_never_a_site()
    {
        static string Ancestors(HttpResponseMessage r) => string.Join(" ", r.Headers.TryGetValues("Content-Security-Policy", out var v) ? v : []).Split("; ").First(x => x.StartsWith("frame-ancestors"));

        // no hub: nobody frames anything
        var plain = await Send(HttpMethod.Get, "/");
        Assert.Equal("frame-ancestors 'none'", Ancestors(plain));
        Assert.True(plain.Headers.Contains("X-Frame-Options"));

        // a hub that is connected and switched on: its origin next to the app's own, on the app port (page and API alike)
        using (var scope = _app.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<Base.Web.HubSettingsStore>().SaveAsync("http://localhost:5999", "pages", "a-test-secret-0000", enabled: true);
        await Task.Delay(TimeSpan.FromSeconds(6));                    // the short memory of the answer
        var framed = await Send(HttpMethod.Get, "/");
        Assert.Equal("frame-ancestors 'self' http://localhost:5999", Ancestors(framed));
        Assert.False(framed.Headers.Contains("X-Frame-Options"));
        Assert.Equal("frame-ancestors 'self' http://localhost:5999", Ancestors(await Send(HttpMethod.Get, "/api/health")));

        // the sites port keeps 'none' and DENY, also for a site's host and the default 404
        var site = await Send(HttpMethod.Get, "/", host: "anything.example.com", port: 8081);
        Assert.Equal("frame-ancestors 'none'", Ancestors(site));
        Assert.True(site.Headers.Contains("X-Frame-Options"));

        // a hub that is switched off frames nothing again
        using (var scope = _app.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<Base.Web.HubSettingsStore>().SaveAsync("http://localhost:5999", "pages", null, enabled: false);
        await Task.Delay(TimeSpan.FromSeconds(6));
        Assert.Equal("frame-ancestors 'none'", Ancestors(await Send(HttpMethod.Get, "/")));
    }
}
