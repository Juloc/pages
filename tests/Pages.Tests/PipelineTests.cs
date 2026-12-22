using System.Net;
using System.Text;
using Base.Core;
using Base.Data;
using Base.Service;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Pages.Proxy;
using Pages.Settings;
using Pages.Sites;

namespace Pages.Tests;

/// <summary>
/// The whole app in memory with a real database (AppKit): the services of the sites and the settings called as a person, and the port split through the real
/// pipeline: a published and a draft site, the preview, and what the app port does with the names of sites. The test server has no ports, so a filter sets the
/// local port of each request from the header X-Test-Port (8080 the app, 8081 the sites, anything else). Needs BASE_TEST_DB (scripts/test.sh starts a throwaway PostgreSQL).
/// </summary>
public sealed partial class PipelineTests : IAsyncLifetime
{
    private readonly FakeProxy _proxy = new();
    private AppKit _kit = null!;
    private Guid _admin;
    private string _token = "";

    public async ValueTask InitializeAsync()
    {
        _kit = await AppKit.StartAsync(background: false, b => b.Services.AddSingleton<IProxyClient>(sp => _proxy.Client(sp.GetRequiredService<IProxyConfigSource>())));
        (_admin, _token) = await _kit.AddPersonAsync("tester", "admin");
        await Settings("example.com", "");                    // publishing needs a domain
    }

    public async ValueTask DisposeAsync() { if (_kit is not null) await _kit.DisposeAsync(); }

    private T Svc<T>() where T : class => _kit.App.Services.GetRequiredService<T>();

    /// <summary>Calls a service as a person of the app (the request scope of the base, as a page would): <paramref name="confirmed"/> is a fresh proof for a step-up.</summary>
    private async Task<Result<TOut>> Run<TIn, TOut>(Service<TIn, TOut> service, TIn input, bool confirmed = true, string role = "admin", bool signedIn = true, Guid? person = null, string? host = null)
    {
        await using var scope = _kit.App.Services.CreateAsyncScope();
        var rs = scope.ServiceProvider.GetRequiredService<RequestScope>();
        rs.SetClient(new ClientInfo("192.0.2.7", "test agent", Host: host));
        if (signedIn) rs.UseCaller(new Caller(person ?? _admin, role, "tester", Caller.DefaultLanguage, Caller.DefaultTheme, null, await SessionOf(person ?? _admin), "", false, confirmed ? DateTimeOffset.UtcNow : null));
        // a step-up service runs only when the button of its form pressed it (decision 762); the scope's internal switch stands in for that press
        if (confirmed && service.Info.StepUp is { } purpose)
            typeof(RequestScope).GetMethod("ConfirmByButton", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(rs, [purpose]);
        return await rs.Run(service, input, CancellationToken.None);
    }

    /// <summary>The id of the person's real session: a write service checks inside its transaction that the session still holds (AUTH-12).</summary>
    private async Task<Guid> SessionOf(Guid person) =>
        await Svc<Npgsql.NpgsqlDataSource>().ScalarAsync<Guid?>("select id from sessions where user_id = $1 limit 1", CancellationToken.None, person) ?? Guid.NewGuid();

    private static T Ok<T>(Result<T> r) { Assert.True(r.Ok, r.Error?.Code); return r.Value; }
    private static void Refused<T>(Result<T> r, string code) { Assert.False(r.Ok); Assert.Equal(code, r.Error!.Code); }

    private async Task<HttpResponseMessage> Http(string url, string? host = null, int port = 8080, string? cookie = null, HttpMethod? method = null)
    {
        var req = new HttpRequestMessage(method ?? HttpMethod.Get, url);
        req.Headers.Add("X-Test-Port", port.ToString());
        if (host is not null) req.Headers.Host = host;
        if (cookie is not null) req.Headers.Add("Cookie", cookie);
        return await _kit.Client.SendAsync(req);
    }

    private static async Task<string> Text(HttpResponseMessage r) => await r.Content.ReadAsStringAsync();

    private async Task Settings(string domain = "example.com", string preview = "preview.example.com", string? target = null) =>
        Ok(await Run(Svc<UpdatePagesSettings>(), new PagesSettings(domain, preview, target)));

    private async Task<Guid> MakeSite(string name, string html)
    {
        var site = Ok(await Run(Svc<CreateSite>(), new SiteRequest(name)));
        Ok(await Run(Svc<WriteSiteFile>(), new SiteFileWrite(site.Id, "index.html", new MemoryStream(Encoding.UTF8.GetBytes(html)), null)));
        return site.Id;
    }

    private async Task Publish(Guid id) => Ok(await Run(Svc<PublishSite>(), id));

    [Fact]
    public async Task The_fallback_switch_is_set_by_an_update_carried_in_the_site_and_served_on_the_sites_port()
    {
        await Settings();
        var id = await MakeSite("spa", "<h1>start</h1>");
        await Publish(id);
        Assert.False(Ok(await Run(Svc<ReadSiteRow>(), id)).FallbackIndex);
        Assert.Equal(HttpStatusCode.NotFound, (await Http("/x/y", "spa.example.com", 8081)).StatusCode);
        Assert.True(Ok(await Run(Svc<UpdateSite>(), new SiteUpdate(id, null, null, true))).FallbackIndex);
        Assert.True(Ok(await Run(Svc<ReadSiteRow>(), id)).FallbackIndex);
        var served = await Http("/x/y", "spa.example.com", 8081);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal("<h1>start</h1>", await Text(served));
        Assert.Equal(HttpStatusCode.NotFound, (await Http("/.hidden", "spa.example.com", 8081)).StatusCode);
        // another field in an update leaves the switch alone
        Ok(await Run(Svc<UpdateSite>(), new SiteUpdate(id, null, true)));
        Assert.True(Ok(await Run(Svc<ReadSiteRow>(), id)).FallbackIndex);
    }

    [Fact]
    public async Task A_rename_and_a_switch_are_written_to_the_audit()
    {
        await Settings();
        var id = await MakeSite("old-name", "<h1>x</h1>");
        Ok(await Run(Svc<UpdateSite>(), new SiteUpdate(id, "new-name", null)));
        Ok(await Run(Svc<UpdateSite>(), new SiteUpdate(id, null, null, true)));
        await using var db = await Db();
        await using var cmd = db.CreateCommand("select event, detail from account_audit where event in ('site.rename', 'site.update') order by id");
        await using var r = await cmd.ExecuteReaderAsync();
        var lines = new List<(string, string)>();
        while (await r.ReadAsync()) lines.Add((r.GetString(0), r.GetString(1)));
        Assert.Equal(2, lines.Count);
        Assert.Equal(("site.rename", "old-name -> new-name"), lines[0]);
        Assert.Equal("site.update", lines[1].Item1);
        Assert.Contains("fallback=True", lines[1].Item2);
    }

    [Fact]
    public async Task The_two_ports_a_published_site_a_draft_and_the_preview_through_the_whole_pipeline()
    {
        await Settings();
        var blog = await MakeSite("blog", "<h1>blog live</h1>");
        var secret = await MakeSite("secret", "<h1>SECRET DRAFT</h1>");
        await Publish(blog);

        // a published site answers under its host on the sites port, and not under another host
        Assert.Equal("<h1>blog live</h1>", await Text(await Http("/", "blog.example.com", 8081)));
        Assert.Equal(HttpStatusCode.NotFound, (await Http("/", "other.example.com", 8081)).StatusCode);
        // a draft answers exactly like an unknown name
        var draft = await Http("/", "secret.example.com", 8081);
        var unknown = await Http("/", "nothing.example.com", 8081);
        Assert.Equal(HttpStatusCode.NotFound, draft.StatusCode);
        Assert.Equal(await Text(unknown), await Text(draft));
        Assert.False(draft.Headers.Contains("Set-Cookie"));

        // the sites port never serves the app: no path of the app, with the session cookie or without
        foreach (var path in new[] { "/api/health", "/api/about", "/base/base.css", "/index.html", "/", "/account", "/settings" })
        {
            var r = await Http(path, "localhost", 8081, cookie: $"{Cookies.SessionName(new AppId(PagesHost.AppIdValue), https: false)}={_token}");
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
            Assert.Contains("Nothing here.", await Text(r));
        }
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Http("/", "blog.example.com", 8081, method: HttpMethod.Post)).StatusCode);

        // on the app port: the app answers; the names of sites and the preview host are refused with 421
        Assert.Equal(HttpStatusCode.OK, (await Http("/api/health")).StatusCode);
        Assert.Equal(HttpStatusCode.MisdirectedRequest, (await Http("/", "blog.example.com")).StatusCode);
        Assert.Equal(HttpStatusCode.MisdirectedRequest, (await Http("/", "secret.example.com")).StatusCode);
        Assert.Equal(HttpStatusCode.MisdirectedRequest, (await Http("/", "preview.example.com")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Http("/api/health", "app.example.com")).StatusCode);          // a name that is no site: the app
        Assert.DoesNotContain("blog live", await Text(await Http("/", "app.example.com")));
        // any other port is nothing
        Assert.Equal(HttpStatusCode.NotFound, (await Http("/api/health", port: 9999)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Http("/", "blog.example.com", 0)).StatusCode);

        // the preview: no cookie, no draft; the link once; then the draft at the root, only on the preview host
        Assert.Equal(HttpStatusCode.NotFound, (await Http("/", "preview.example.com", 8081)).StatusCode);
        var link = Ok(await Run(Svc<CreatePreviewLink>(), new PreviewAsk(secret, "http")));
        var url = new Uri(link.Url);
        Assert.Equal("preview.example.com", url.Host);
        var redeem = await Http(url.AbsolutePath, url.Host, 8081);
        Assert.Equal(HttpStatusCode.Found, redeem.StatusCode);
        var cookie = redeem.Headers.GetValues("Set-Cookie").First().Split(';')[0];
        Assert.StartsWith("__Host-preview=", cookie);                   // the preview cookie, and only that one
        Assert.Single(redeem.Headers.GetValues("Set-Cookie"));
        Assert.Equal("<h1>SECRET DRAFT</h1>", await Text(await Http("/", "preview.example.com", 8081, cookie)));
        Assert.Equal(HttpStatusCode.NotFound, (await Http(url.AbsolutePath, url.Host, 8081)).StatusCode);                          // once
        Assert.Equal(HttpStatusCode.NotFound, (await Http("/", "secret.example.com", 8081, cookie)).StatusCode);                  // not under its own name
        Assert.Equal("<h1>blog live</h1>", await Text(await Http("/", "blog.example.com", 8081, cookie)));                          // the cookie means nothing there
        Assert.DoesNotContain("Set-Cookie", string.Join(" ", (await Http("/", "blog.example.com", 8081)).Headers.Select(h => h.Key)));   // no cookie on a site
        // an expired preview session is refused (aged in the database)
        await using (var db = await Db()) await using (var cmd = db.CreateCommand("update previews set expires_at = now() - interval '1 minute'")) await cmd.ExecuteNonQueryAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await Http("/", "preview.example.com", 8081, cookie)).StatusCode);

        // the hand instruction names the container port until a target is set, then the target
        var route = Ok(await Run(Svc<ReadRoute>(), blog));
        Assert.Equal(8081, route.SitesPort);
        Assert.Null(route.SitesTarget);
        await Settings(target: "server.example.com:8091");
        Assert.Equal("server.example.com:8091", Ok(await Run(Svc<ReadRoute>(), blog)).SitesTarget);
        var bad = await Run(Svc<UpdatePagesSettings>(), new PagesSettings("example.com", "", "not a host!"));
        Assert.Equal(ErrorKind.Invalid, bad.Error!.Kind);
        Assert.True(bad.Error.Fields!.ContainsKey("sitesTarget"));

        // taking a site back is at once: the site answers 404 again
        Ok(await Run(Svc<UnpublishSite>(), blog));
        Assert.Equal(HttpStatusCode.NotFound, (await Http("/", "blog.example.com", 8081)).StatusCode);
    }

    [Fact]
    public async Task Limits_paths_and_the_permissions_of_the_services_hold()
    {
        var id = await MakeSite("probe", "<p>x</p>");
        // dot-files and ways out are refused before anything is asked of the database: a relative way out, an absolute path, a backslash
        foreach (var bad in new[] { ".env", "a/.git/x", "../x", "/etc/x", "a\\b", "a/../../x" })
            Refused(await Run(Svc<WriteSiteFile>(), new SiteFileWrite(id, bad, new MemoryStream([1]), 1)), "path_invalid");
        Refused(await Run(Svc<ReadSiteFile>(), new SitePath(id, "../x")), "path_invalid");
        Refused(await Run(Svc<DeleteSiteFile>(), new SitePath(id, "/etc/x")), "path_invalid");
        Refused(await Run(Svc<MoveSiteFile>(), new MoveRequest(id, "index.html", "../x")), "path_invalid");
        // a file of 51 MB is refused by its declared size, before it is read
        var big = await Run(Svc<WriteSiteFile>(), new SiteFileWrite(id, "big.bin", new MemoryStream(new byte[51 * 1024 * 1024]), 51L * 1024 * 1024));
        Refused(big, "file_too_large");
        Assert.DoesNotContain(Ok(await Run(Svc<ReadSiteFiles>(), id)), f => f.Path == "big.bin");
        // everything needs a session and the permission of its kind
        Refused(await Run(Svc<ReadSites>(), new SitesQuery(null, 30), signedIn: false), "auth.none");
        Refused(await Run(Svc<PublishSite>(), id, signedIn: false), "auth.none");
        Refused(await Run(Svc<ReadSites>(), new SitesQuery(null, 30), role: "nobody"), "forbidden");
        Refused(await Run(Svc<ReadPagesSettings>(), default, role: "nobody"), "forbidden");
        Refused(await Run(Svc<UpdatePagesSettings>(), new PagesSettings("example.com", "", ""), role: "nobody"), "forbidden");
        // another person's site is not found (DATA-03): the owner scope holds in every statement
        var other = Guid.NewGuid();
        Assert.Null(await Svc<SiteStore>().FindAsync(other, id));
        // a delete of a site needs a fresh proof, and with it the site is gone
        Refused(await Run(Svc<DeleteSite>(), id, confirmed: false), "stepup.needed");
        Ok(await Run(Svc<ReadSiteRow>(), id));
        Ok(await Run(Svc<DeleteSite>(), id));
        Refused(await Run(Svc<ReadSiteRow>(), id), "not_found");
        // a file read back is opened for a download: the service gives the path, the page sends it as an attachment
        var kept = await MakeSite("kept", "<p>y</p>");
        var open = Ok(await Run(Svc<ReadSiteFile>(), new SitePath(kept, "index.html")));
        Assert.EndsWith("index.html", open.FullPath);
        Assert.Equal("<p>y</p>", await File.ReadAllTextAsync(open.FullPath));
    }

    [Fact]
    public async Task The_app_describes_itself_and_the_accent_is_the_one_of_the_style_sheet()
    {
        var about = await Http("/api/about");        // no session needed
        Assert.Equal(HttpStatusCode.OK, about.StatusCode);
        var j = System.Text.Json.JsonDocument.Parse(await Text(about)).RootElement;
        Assert.Equal("pages", j.GetProperty("id").GetString());
        Assert.Equal("Pages", j.GetProperty("name").GetString());
        Assert.Equal("globe", j.GetProperty("icon").GetString());
        Assert.Equal("/", j.GetProperty("start").GetString());
        Assert.Equal(["admin"], j.GetProperty("roles").EnumerateArray().Select(r => r.GetProperty("key").GetString()).ToArray());
        Assert.Contains("static", j.GetProperty("description").GetProperty("en").GetString()!, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(j.GetProperty("description").GetProperty("de").GetString()));
        // the same number as --accent-hue in the style sheet (COLOR-01)
        var css = File.ReadAllText(Path.Combine(Root(), "src", "Pages", "Assets", "app.css"));
        var hue = int.Parse(System.Text.RegularExpressions.Regex.Match(css, @"--accent-hue:\s*(\d+)").Groups[1].Value);
        Assert.Equal(hue, j.GetProperty("accentHue").GetInt32());
    }

    private static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Pages.slnx"))) return d.FullName;
        throw new InvalidOperationException("Pages.slnx not found");
    }

    [Fact]
    public async Task The_sites_port_lets_nothing_be_framed_and_the_app_port_follows_the_base()
    {
        static string Ancestors(HttpResponseMessage r) => string.Join(" ", r.Headers.TryGetValues("Content-Security-Policy", out var v) ? v : []).Split("; ").First(x => x.StartsWith("frame-ancestors"));

        // no hub is connected: the app frames nothing either
        Assert.Equal("frame-ancestors 'none'", Ancestors(await Http("/api/health")));
        // the sites port keeps 'none' and DENY, also for a site's host and the default 404
        var site = await Http("/", "anything.example.com", 8081);
        Assert.Equal("frame-ancestors 'none'", Ancestors(site));
        Assert.True(site.Headers.Contains("X-Frame-Options"));
    }

    private async Task<NpgsqlDataSource> Db()
    {
        var b = new NpgsqlConnectionStringBuilder(AppKit.Database()) { SearchPath = await SchemaAsync() };
        return NpgsqlDataSource.Create(b.ConnectionString);
    }

    private async Task<string> SchemaAsync() => (string)(await Svc<NpgsqlDataSource>().CreateCommand("select current_schema()").ExecuteScalarAsync())!;
}
