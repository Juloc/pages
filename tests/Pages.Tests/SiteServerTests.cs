using Microsoft.AspNetCore.Http;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Pages.Serving;
using Pages.Sites;

namespace Pages.Tests;

/// <summary>The sites port against a fake directory and a real folder on disk: what is answered for which host and path, and with which headers.</summary>
public sealed class SiteServerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pages-test-" + Guid.NewGuid().ToString("N"));
    private readonly Fake _dir = new();
    private readonly FakePreviews _previews = new();
    private readonly SiteFolders _folders;
    private readonly SiteServer _server;
    private readonly IServiceProvider _services = new ServiceCollection().AddLogging().BuildServiceProvider();

    public SiteServerTests()
    {
        _folders = new SiteFolders(_root);
        _dir.Folders = _folders;
        _server = new SiteServer(_dir, _folders, new Previews(_previews));
        _dir.Preview = "preview.example.com";
        _dir.Publish("blog", false, new() { ["index.html"] = "<h1>blog</h1>", ["css/site.css"] = "body{}", ["docs/index.html"] = "docs", ["data.bin"] = "xx", ["a.html"] = "a", ["moved.png"] = "png", ["pic.svg"] = "<svg/>", ["dökü/index.html"] = "umlaut" });
        var blog = _dir.Sites["blog"];
        _dir.Files[(blog.Id, "moved.png")] = _dir.Files[(blog.Id, "moved.png")] with { Type = "text/html; charset=utf-8" };   // as stored when it was x.html
        _dir.Publish("ext", true, new() { ["index.html"] = "ext" });
        _dir.Draft("secret", new() { ["index.html"] = "SECRET DRAFT" });
        // files of a site's folder that must never be served: not in the index, or outside the folder
        File.WriteAllText(Path.Combine(_folders.Of(_dir.Sites["blog"].Id), ".hidden"), "dot");
        File.WriteAllText(Path.Combine(_root, "outside.txt"), "OUTSIDE");
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { /* the temp folder */ } }

    private sealed class FakePreviews : IPreviewStore
    {
        public readonly Dictionary<string, ServedSite> Links = [], Sessions = [];
        public Task<string> CreateLinkAsync(Guid siteId, CancellationToken ct) => throw new NotSupportedException();
        public Task<string?> RedeemLinkAsync(string token, CancellationToken ct)
        {
            if (!Links.Remove(token, out var site)) return Task.FromResult<string?>(null);
            var session = "session-" + token; Sessions[session] = site; return Task.FromResult<string?>(session);
        }
        public Task<ServedSite?> FindSessionAsync(string token, CancellationToken ct) => Task.FromResult(Sessions.GetValueOrDefault(token));
    }

    private sealed class Fake : ISiteDirectory
    {
        public readonly Dictionary<string, ServedSite> Sites = [];
        public readonly Dictionary<string, bool> Published = [];
        public readonly Dictionary<(Guid, string), FileFacts> Files = [];
        public string? Preview { get; set; }
        public SiteFolders? Folders;
        public void Add(string name, bool external, bool published, Dictionary<string, string> files, SiteFolders folders, bool fallback = false)
        {
            var site = new ServedSite(Guid.NewGuid(), name, external, fallback);
            Sites[name] = site; Published[name] = published;
            foreach (var (path, text) in files)
            {
                var bytes = Encoding.UTF8.GetBytes(text);
                var full = Path.Combine(folders.Of(site.Id), path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllBytes(full, bytes);
                Files[(site.Id, path)] = new FileFacts(bytes.Length, ContentTypes.For(path), SHA256.HashData(bytes));
            }
        }
        public void Publish(string n, bool e, Dictionary<string, string> f, bool fallback = false) => Add(n, e, true, f, Folders!, fallback);
        public void Draft(string n, Dictionary<string, string> f) => Add(n, false, false, f, Folders!);
        public Task<ServedSite?> FindPublishedAsync(string host, CancellationToken ct)
        {
            var name = SiteDirectory.NameOf(host, "example.com");
            return Task.FromResult(name is not null && Sites.TryGetValue(name, out var s) && Published[name] ? s : null);
        }
        public Task<string?> PreviewHostAsync(CancellationToken ct) => Task.FromResult(Preview);
        public Task<FileFacts?> FindFileAsync(Guid siteId, string path, CancellationToken ct) => Task.FromResult(Files.GetValueOrDefault((siteId, path)));
    }

    private async Task<(int Status, string Body, IHeaderDictionary Headers)> Get(string host, string path, string method = "GET", string? query = null, string? cookie = null, string? accept = null)
    {
        var ctx = new DefaultHttpContext { RequestServices = _services };
        ctx.Request.Method = method; ctx.Request.Host = new HostString(host); ctx.Request.Path = path;
        if (query is not null) ctx.Request.QueryString = new QueryString(query);
        if (cookie is not null) ctx.Request.Headers.Cookie = cookie;
        if (accept is not null) ctx.Request.Headers.Accept = accept;
        ctx.Response.Body = new MemoryStream();
        await _server.HandleAsync(ctx);
        ctx.Response.Body.Position = 0;
        return (ctx.Response.StatusCode, await new StreamReader(ctx.Response.Body).ReadToEndAsync(), ctx.Response.Headers);
    }

    [Fact]
    public async Task A_published_site_answers_under_its_host_and_gives_index_for_folders()
    {
        Assert.Equal("<h1>blog</h1>", (await Get("blog.example.com", "/")).Body);
        Assert.Equal("<h1>blog</h1>", (await Get("blog.example.com", "/index.html")).Body);
        Assert.Equal("docs", (await Get("blog.example.com", "/docs/")).Body);
        Assert.Equal("body{}", (await Get("blog.example.com", "/css/site.css")).Body);
        Assert.Equal("text/css; charset=utf-8", (await Get("BLOG.Example.com", "/css/site.css")).Headers.ContentType);
    }

    [Fact]
    public async Task With_the_fallback_switch_an_unknown_path_shows_the_start_page_and_nothing_else_changes()
    {
        _dir.Publish("spa", false, new() { ["index.html"] = "<h1>spa</h1>", ["app.js"] = "js", ["docs/index.html"] = "docs" }, fallback: true);
        _dir.Publish("empty", false, new() { ["a.html"] = "a" }, fallback: true);
        File.WriteAllText(Path.Combine(_folders.Of(_dir.Sites["spa"].Id), ".hidden"), "dot");
        var r = await Get("spa.example.com", "/some/where");
        Assert.Equal(200, r.Status);
        Assert.Equal("<h1>spa</h1>", r.Body);
        Assert.Equal("text/html; charset=utf-8", r.Headers.ContentType);
        Assert.Contains("default-src", r.Headers.ContentSecurityPolicy.ToString());
        Assert.Equal("", (await Get("spa.example.com", "/some/where", "HEAD")).Body);
        Assert.Equal("js", (await Get("spa.example.com", "/app.js")).Body);                  // a real file still wins
        Assert.Equal(301, (await Get("spa.example.com", "/docs")).Status);                  // a folder without slash still redirects
        foreach (var bad in new[] { "/.hidden", "/../x", "/%2e%2e/x", "/a/.git/x", "/_kit/x", "/_kit", "/_kit/" })
            Assert.Equal(404, (await Get("spa.example.com", bad)).Status);
        Assert.Equal(404, (await Get("empty.example.com", "/nothing")).Status);              // no root index.html
        Assert.Equal(404, (await Get("blog.example.com", "/some/where")).Status);            // switch off
    }

    [Fact]
    public async Task A_folder_without_the_slash_goes_to_the_slash_and_keeps_the_query()
    {
        var r = await Get("blog.example.com", "/docs", query: "?x=1");
        Assert.Equal(301, r.Status);
        Assert.Equal("/docs/?x=1", r.Headers.Location);
    }

    [Fact]
    public async Task A_site_does_not_answer_under_another_host()
    {
        Assert.Equal(404, (await Get("other.example.com", "/")).Status);
        Assert.Equal(404, (await Get("blog.example.org", "/")).Status);
        Assert.Equal(404, (await Get("example.com", "/")).Status);
        Assert.Equal(404, (await Get("x.blog.example.com", "/")).Status);
        Assert.Equal(404, (await Get("", "/")).Status);
    }

    [Fact]
    public async Task A_draft_and_an_unknown_name_give_exactly_the_same_answer()
    {
        var draft = await Get("secret.example.com", "/");
        var unknown = await Get("nothing.example.com", "/");
        Assert.Equal(404, draft.Status);
        Assert.Equal(unknown.Status, draft.Status);
        Assert.Equal(unknown.Body, draft.Body);
        Assert.DoesNotContain("SECRET", draft.Body);
        Assert.Equal(unknown.Headers.ContentType, draft.Headers.ContentType);
        Assert.Equal(unknown.Headers.ContentSecurityPolicy, draft.Headers.ContentSecurityPolicy);
    }

    [Theory]
    [InlineData("/.hidden")]
    [InlineData("/%2e%2e/outside.txt")]
    [InlineData("/../outside.txt")]
    [InlineData("/css/../../outside.txt")]
    [InlineData("/..%2foutside.txt")]
    [InlineData("/.upload-1")]
    [InlineData("/missing.html")]
    [InlineData("//index.html")]
    [InlineData("/css/")]
    [InlineData("/api/health")]
    [InlineData("/api/sites")]
    [InlineData("/base/base.css")]
    [InlineData("/_preview/abc")]
    public async Task Dot_files_unindexed_files_and_ways_out_are_not_served(string path)
    {
        var r = await Get("blog.example.com", path);
        Assert.Equal(404, r.Status);
        Assert.DoesNotContain("OUTSIDE", r.Body);
        Assert.DoesNotContain("dot", r.Body);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/api/health")]
    [InlineData("/api/sites")]
    [InlineData("/base/base.css")]
    [InlineData("/_preview/abc")]
    [InlineData("/index.html")]
    public async Task Every_app_path_asked_on_the_sites_port_gets_the_site_answer_never_the_app(string path)
    {
        var r = await Get("app.example.com", path);
        Assert.Equal(404, r.Status);
        Assert.Contains("Nothing here.", r.Body);
    }

    [Fact]
    public async Task Only_get_and_head_and_never_a_cookie()
    {
        foreach (var m in new[] { "POST", "PUT", "DELETE", "PATCH", "OPTIONS" })
        {
            var r = await Get("blog.example.com", "/", m);
            Assert.Equal(405, r.Status);
            Assert.Equal("GET, HEAD", r.Headers.Allow);
        }
        foreach (var path in new[] { "/", "/css/site.css", "/nothing" })
        {
            var r = await Get("blog.example.com", path);
            Assert.False(r.Headers.ContainsKey("Set-Cookie"));
        }
        var head = await Get("blog.example.com", "/", "HEAD");
        Assert.Equal(200, head.Status);
        Assert.Equal("", head.Body);
    }

    [Fact]
    public async Task Every_kind_of_answer_carries_the_headers_and_the_policy()
    {
        Assert.DoesNotContain("()=", SiteServer.Csp(false));
        foreach (var (host, path) in new[] { ("blog.example.com", "/"), ("blog.example.com", "/nothing"), ("nothing.example.com", "/"), ("blog.example.com", "/docs") })
        {
            var h = (await Get(host, path)).Headers;
            Assert.Equal("nosniff", h.XContentTypeOptions);
            Assert.Equal("no-referrer", h["Referrer-Policy"]);
            Assert.Equal("DENY", h.XFrameOptions);
            Assert.Equal("same-origin", h["Cross-Origin-Resource-Policy"]);
            Assert.Contains("frame-ancestors 'none'", h.ContentSecurityPolicy.ToString());
            Assert.Contains("form-action 'none'", h.ContentSecurityPolicy.ToString());
            Assert.DoesNotContain("https:", h.ContentSecurityPolicy.ToString());
            Assert.Contains("camera=()", h["Permissions-Policy"].ToString());
        }
    }

    [Fact]
    public async Task The_switch_widens_only_the_five_source_lists_and_never_connect_or_frames()
    {
        var strict = SiteServer.Csp(false);
        var open = SiteServer.Csp(true);
        Assert.DoesNotContain("https:", strict);
        foreach (var d in new[] { "img-src", "font-src", "style-src", "media-src", "script-src" })
            Assert.Contains(d + " ", open);
        // with the https sources taken out the two policies are the same but for the five lists
        var directives = open.Split("; ").Where(x => !new[] { "img-src", "font-src", "style-src", "media-src", "script-src" }.Any(d => x.StartsWith(d + " "))).ToList();
        Assert.Equal(strict.Split("; ").ToList(), directives);
        foreach (var csp in new[] { strict, open })
        {
            Assert.Contains("connect-src 'self'", csp);
            Assert.Contains("frame-src 'self'", csp);
            Assert.Contains("frame-ancestors 'none'", csp);
            Assert.Contains("form-action 'none'", csp);
            Assert.Contains("object-src 'none'", csp);
        }
        var served = (await Get("ext.example.com", "/")).Headers.ContentSecurityPolicy.ToString();
        Assert.Equal(open, served);
    }

    [Fact]
    public async Task An_unknown_type_is_a_download_and_ranges_and_etags_work()
    {
        var bin = await Get("blog.example.com", "/data.bin");
        Assert.Equal("attachment", bin.Headers.ContentDisposition);
        Assert.Equal("application/octet-stream", bin.Headers.ContentType);
        var first = await Get("blog.example.com", "/a.html");
        Assert.False(string.IsNullOrEmpty(first.Headers.ETag));

        var ctx = new DefaultHttpContext { RequestServices = _services };
        ctx.Request.Method = "GET"; ctx.Request.Host = new HostString("blog.example.com"); ctx.Request.Path = "/a.html";
        ctx.Request.Headers.IfNoneMatch = first.Headers.ETag;
        ctx.Response.Body = new MemoryStream();
        await _server.HandleAsync(ctx);
        Assert.Equal(304, ctx.Response.StatusCode);

        var ranged = new DefaultHttpContext { RequestServices = _services };
        ranged.Request.Method = "GET"; ranged.Request.Host = new HostString("blog.example.com"); ranged.Request.Path = "/index.html";
        ranged.Request.Headers.Range = "bytes=0-3";
        ranged.Response.Body = new MemoryStream();
        await _server.HandleAsync(ranged);
        Assert.Equal(206, ranged.Response.StatusCode);
    }

    [Fact]
    public void The_sites_port_is_told_apart_by_the_local_port_and_nothing_else()
    {
        var ctx = new DefaultHttpContext();
        ctx.Connection.LocalPort = SiteServer.Port;
        ctx.Request.Host = new HostString("app.example.com");
        Assert.Equal(SiteServer.Branch.Sites, SiteServer.BranchOf(ctx));
        ctx.Connection.LocalPort = SiteServer.AppPort;
        ctx.Request.Host = new HostString("blog.example.com");   // a site's host on the app port is still the app
        Assert.Equal(SiteServer.Branch.App, SiteServer.BranchOf(ctx));
    }

    [Theory]
    [InlineData("blog.example.com", "example.com", "blog")]
    [InlineData("blog.localhost", "localhost", "blog")]
    [InlineData("a.b.example.com", "example.com", null)]
    [InlineData("example.com", "example.com", null)]
    [InlineData("blog.example.com", null, null)]
    [InlineData("blogexample.com", "example.com", null)]
    [InlineData(".example.com", "example.com", null)]
    [InlineData("a_b.example.com", "example.com", null)]
    [InlineData("-a.example.com", "example.com", null)]
    [InlineData("a-.example.com", "example.com", null)]
    public void The_name_of_a_site_comes_from_the_host(string host, string? domain, string? name) => Assert.Equal(name, SiteDirectory.NameOf(host, domain));

    // ---- the preview host (2c)

    private string Link(string site) { var t = PreviewStore.NewToken(); _previews.Links[t] = _dir.Sites[site]; return t; }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/css/site.css")]
    [InlineData("/_preview/")]
    [InlineData("/_preview/wrong")]
    [InlineData("/api/sites")]
    public async Task No_path_on_the_preview_host_answers_without_a_valid_cookie(string path)
    {
        Assert.Equal(404, (await Get("preview.example.com", path)).Status);
        Assert.Equal(404, (await Get("preview.example.com", path, cookie: "__Host-preview=nonsense")).Status);
        Assert.Equal(404, (await Get("preview.example.com", path, cookie: "other=" + Link("secret"))).Status);   // a link token is not a session
    }

    [Fact]
    public async Task A_link_sets_the_cookie_once_and_the_draft_shows_at_the_root()
    {
        var token = Link("secret");
        var r = await Get("preview.example.com", "/_preview/" + token);
        Assert.Equal(302, r.Status);
        Assert.Equal("/", r.Headers.Location);
        var cookie = r.Headers.SetCookie.ToString();
        Assert.Contains("__Host-preview=", cookie);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("max-age=600", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain", cookie, StringComparison.OrdinalIgnoreCase);

        var value = cookie.Split(';')[0];
        var page = await Get("preview.example.com", "/", cookie: value);
        Assert.Equal(200, page.Status);
        Assert.Equal("SECRET DRAFT", page.Body);
        Assert.Equal("no-store", page.Headers.CacheControl);
        Assert.Equal("noindex, nofollow", page.Headers["X-Robots-Tag"]);
        Assert.Contains("frame-ancestors 'none'", page.Headers.ContentSecurityPolicy.ToString());

        // the link works once
        Assert.Equal(404, (await Get("preview.example.com", "/_preview/" + token)).Status);
    }

    [Fact]
    public async Task A_session_shows_its_own_site_and_never_another()
    {
        var a = (await Get("preview.example.com", "/_preview/" + Link("secret"))).Headers.SetCookie.ToString().Split(';')[0];
        var b = (await Get("preview.example.com", "/_preview/" + Link("blog"))).Headers.SetCookie.ToString().Split(';')[0];
        Assert.Equal("SECRET DRAFT", (await Get("preview.example.com", "/", cookie: a)).Body);
        Assert.Equal("<h1>blog</h1>", (await Get("preview.example.com", "/", cookie: b)).Body);
        Assert.Equal(404, (await Get("preview.example.com", "/a.html", cookie: a)).Status);    // a file of blog, not of secret
    }

    [Fact]
    public async Task The_cookie_and_the_link_path_mean_nothing_on_any_other_host()
    {
        var token = Link("secret");
        var cookie = (await Get("preview.example.com", "/_preview/" + token)).Headers.SetCookie.ToString().Split(';')[0];
        // a draft stays a draft under its own name, even for the person with a valid cookie
        Assert.Equal(404, (await Get("secret.example.com", "/", cookie: cookie)).Status);
        // a published site ignores the cookie and shows itself
        Assert.Equal("<h1>blog</h1>", (await Get("blog.example.com", "/", cookie: cookie)).Body);
        // the link path is just a missing file there, and uses up nothing
        var other = Link("secret");
        Assert.Equal(404, (await Get("blog.example.com", "/_preview/" + other)).Status);
        Assert.Equal(404, (await Get("secret.example.com", "/_preview/" + other)).Status);
        Assert.Equal(302, (await Get("preview.example.com", "/_preview/" + other)).Status);
        // and no site host sets a cookie in answer to it
        Assert.False((await Get("blog.example.com", "/_preview/" + Link("secret"))).Headers.ContainsKey("Set-Cookie"));
    }

    [Fact]
    public async Task Without_a_preview_host_there_is_no_preview()
    {
        _dir.Preview = null;
        var token = Link("secret");
        Assert.Equal(404, (await Get("preview.example.com", "/_preview/" + token)).Status);
        Assert.Equal(404, (await Get("preview.example.com", "/")).Status);
    }

    [Theory]
    [InlineData("localhost", true)]
    [InlineData("localhost:8081", true)]
    [InlineData("preview.example.com", true)]
    [InlineData("a-b.c1.d", true)]
    [InlineData("-a.com", false)]
    [InlineData("a..com", false)]
    [InlineData("A.com", false)]
    [InlineData("a.com:0", false)]
    [InlineData("a.com:99999", false)]
    [InlineData("a b.com", false)]
    [InlineData("a/b", false)]
    [InlineData("", false)]
    public void Host_settings_are_checked(string host, bool ok) => Assert.Equal(ok, SitesSettings.IsHost(host));

    // ---- the site's own page for unknown addresses

    private const string Navigation = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";

    [Fact]
    public async Task A_site_with_404_html_answers_unknown_addresses_with_it_and_status_404()
    {
        _dir.Publish("own", false, new() { ["index.html"] = "start", ["404.html"] = "<h1>own 404</h1>", ["docs/index.html"] = "docs" });
        var file = await Get("own.example.com", "/index.html");
        foreach (var path in new[] { "/nope", "/nope/", "/docs/missing.html", "/.hidden", "//index.html" })
        {
            var r = await Get("own.example.com", path, accept: Navigation);
            Assert.Equal(404, r.Status);
            Assert.Equal("<h1>own 404</h1>", r.Body);
            Assert.Equal("text/html; charset=utf-8", r.Headers.ContentType);
            foreach (var header in new[] { "X-Content-Type-Options", "Referrer-Policy", "X-Frame-Options", "Content-Security-Policy", "Cross-Origin-Resource-Policy", "Permissions-Policy", "Cache-Control" })
                Assert.Equal(file.Headers[header].ToString(), r.Headers[header].ToString());
        }
        // a condition or a range does not turn the 404 into something else: no ETag
        Assert.False((await Get("own.example.com", "/nope")).Headers.ContainsKey("ETag"));

        var head = await Get("own.example.com", "/nope", "HEAD", accept: Navigation);
        Assert.Equal(404, head.Status);
        Assert.Equal("", head.Body);
        Assert.Equal((long?)"<h1>own 404</h1>".Length, head.Headers.ContentLength);

        // the file itself is an ordinary address
        var direct = await Get("own.example.com", "/404.html");
        Assert.Equal(200, direct.Status);
        Assert.Equal("<h1>own 404</h1>", direct.Body);
        Assert.Equal("docs", (await Get("own.example.com", "/docs/")).Body);
    }

    [Theory]
    [InlineData("/missing.png", "image/avif,image/webp,image/*,*/*;q=0.8")]
    [InlineData("/missing.js", "*/*")]
    [InlineData("/missing.css", null)]
    [InlineData("/data", "application/json")]
    public async Task A_missing_picture_or_script_gets_the_plain_404(string path, string? accept)
    {
        _dir.Publish("own", false, new() { ["404.html"] = "<h1>own 404</h1>" });
        var r = await Get("own.example.com", path, accept: accept);
        Assert.Equal(404, r.Status);
        Assert.Contains("Nothing here.", r.Body);
    }

    [Fact]
    public async Task A_site_never_gets_the_404_page_of_another_site_and_a_draft_has_none_under_its_name()
    {
        _dir.Publish("own", false, new() { ["404.html"] = "<h1>own 404</h1>" });
        _dir.Draft("hidden", new() { ["404.html"] = "<h1>DRAFT 404</h1>" });
        foreach (var host in new[] { "blog.example.com", "hidden.example.com", "nothing.example.com" })
        {
            var r = await Get(host, "/nope", accept: Navigation);
            Assert.Equal(404, r.Status);
            Assert.Contains("Nothing here.", r.Body);
        }
        // the preview shows the draft's own page, with the marks of the preview
        var cookie = (await Get("preview.example.com", "/_preview/" + Link("hidden"))).Headers.SetCookie.ToString().Split(';')[0];
        var preview = await Get("preview.example.com", "/nope", cookie: cookie, accept: Navigation);
        Assert.Equal(404, preview.Status);
        Assert.Equal("<h1>DRAFT 404</h1>", preview.Body);
        Assert.Equal("no-store", preview.Headers.CacheControl);
        Assert.Equal("noindex, nofollow", preview.Headers["X-Robots-Tag"]);
    }

    [Fact]
    public async Task With_the_start_page_switch_on_the_start_page_goes_first()
    {
        _dir.Publish("spa", false, new() { ["index.html"] = "start", ["404.html"] = "own" }, fallback: true);
        var r = await Get("spa.example.com", "/nope", accept: Navigation);
        Assert.Equal(200, r.Status);
        Assert.Equal("start", r.Body);
    }

    [Fact]
    public async Task A_404_html_below_the_top_folder_is_no_own_page()
    {
        _dir.Publish("deep", false, new() { ["docs/404.html"] = "deep" });
        Assert.Contains("Nothing here.", (await Get("deep.example.com", "/docs/nope", accept: Navigation)).Body);
    }

    // ---- the review

    [Fact]
    public async Task The_type_comes_from_the_path_not_from_what_was_stored()
    {
        var r = await Get("blog.example.com", "/moved.png");
        Assert.Equal("image/png", r.Headers.ContentType);
        Assert.DoesNotContain("text/html", r.Headers.ContentType.ToString());
    }

    [Fact]
    public async Task A_vector_picture_is_sandboxed_and_a_page_is_not()
    {
        Assert.Contains("sandbox", (await Get("blog.example.com", "/pic.svg")).Headers.ContentSecurityPolicy.ToString().Split("; "));
        Assert.DoesNotContain("sandbox", (await Get("blog.example.com", "/")).Headers.ContentSecurityPolicy.ToString().Split("; "));
    }

    [Fact]
    public async Task A_non_ascii_folder_redirects_with_the_encoded_path()
    {
        var r = await Get("blog.example.com", "/dökü");
        Assert.Equal(301, r.Status);
        Assert.Equal("/d%C3%B6k%C3%BC/", r.Headers.Location);
        Assert.Equal("umlaut", (await Get("blog.example.com", "/dökü/")).Body);
    }

    [Fact]
    public async Task The_port_of_the_host_is_not_part_of_the_name_and_a_forwarded_host_means_nothing()
    {
        Assert.Equal("<h1>blog</h1>", (await Get("blog.example.com:8081", "/")).Body);
        var ctx = new DefaultHttpContext { RequestServices = _services };
        ctx.Request.Method = "GET"; ctx.Request.Host = new HostString("app.example.com"); ctx.Request.Path = "/";
        ctx.Request.Headers["X-Forwarded-Host"] = "blog.example.com";
        ctx.Request.Headers["Forwarded"] = "host=blog.example.com";
        ctx.Response.Body = new MemoryStream();
        await _server.HandleAsync(ctx);
        Assert.Equal(404, ctx.Response.StatusCode);
    }

    [Fact]
    public async Task The_preview_host_without_a_session_answers_exactly_like_any_other_404()
    {
        var other = await Get("nothing.example.com", "/");
        var preview = await Get("preview.example.com", "/");
        Assert.Equal(other.Status, preview.Status);
        Assert.Equal(other.Body, preview.Body);
        Assert.Equal(other.Headers.CacheControl, preview.Headers.CacheControl);
        Assert.Equal(other.Headers.ContentSecurityPolicy, preview.Headers.ContentSecurityPolicy);
        Assert.False(preview.Headers.ContainsKey("X-Robots-Tag"));
        var wrong = await Get("preview.example.com", "/_preview/nope");
        Assert.Equal(other.Headers.ContentSecurityPolicy, wrong.Headers.ContentSecurityPolicy);
        Assert.False(wrong.Headers.ContainsKey("X-Robots-Tag"));
    }

    [Fact]
    public async Task A_found_preview_has_no_worker_and_clears_the_storage_of_the_last_draft()
    {
        var redeem = await Get("preview.example.com", "/_preview/" + Link("secret"));
        Assert.Equal("\"storage\"", redeem.Headers["Clear-Site-Data"]);
        var cookie = redeem.Headers.SetCookie.ToString().Split(';')[0];
        Assert.DoesNotContain("cookies", redeem.Headers["Clear-Site-Data"].ToString());
        var page = await Get("preview.example.com", "/", cookie: cookie);
        Assert.Contains("worker-src 'none'", page.Headers.ContentSecurityPolicy.ToString());
        // a live site keeps its own worker rule
        Assert.Contains("worker-src 'self'", (await Get("blog.example.com", "/")).Headers.ContentSecurityPolicy.ToString());
    }

    [Fact]
    public async Task Nobody_registers_a_service_worker_on_the_preview_host()
    {
        var cookie = (await Get("preview.example.com", "/_preview/" + Link("secret"))).Headers.SetCookie.ToString().Split(';')[0];
        var ctx = new DefaultHttpContext { RequestServices = _services };
        ctx.Request.Method = "GET"; ctx.Request.Host = new HostString("preview.example.com"); ctx.Request.Path = "/";
        ctx.Request.Headers.Cookie = cookie; ctx.Request.Headers["Service-Worker"] = "script";
        ctx.Response.Body = new MemoryStream();
        await _server.HandleAsync(ctx);
        Assert.Equal(404, ctx.Response.StatusCode);
    }

    [Fact]
    public async Task Only_get_uses_a_link_up()
    {
        var token = Link("secret");
        Assert.Equal(404, (await Get("preview.example.com", "/_preview/" + token, "HEAD")).Status);
        Assert.Equal(302, (await Get("preview.example.com", "/_preview/" + token)).Status);          // still there for the GET
    }

    [Fact]
    public async Task A_busy_sites_port_tells_visitors_to_come_back()
    {
        var limiter = new SitesLimiter(2);
        Assert.True(limiter.TryEnter()); Assert.True(limiter.TryEnter()); Assert.False(limiter.TryEnter());
        limiter.Exit();
        Assert.True(limiter.TryEnter());
        var busy = new SiteServer(_dir, _folders, null, null, new SitesLimiter(0));
        var ctx = new DefaultHttpContext { RequestServices = _services };
        ctx.Request.Method = "GET"; ctx.Request.Host = new HostString("blog.example.com"); ctx.Request.Path = "/"; ctx.Response.Body = new MemoryStream();
        await busy.HandleAsync(ctx);
        Assert.Equal(503, ctx.Response.StatusCode);
        Assert.Equal("1", ctx.Response.Headers.RetryAfter);
    }

    [Theory]
    [InlineData(8081, SiteServer.Branch.Sites)]
    [InlineData(8080, SiteServer.Branch.App)]
    [InlineData(0, SiteServer.Branch.Nothing)]
    [InlineData(5000, SiteServer.Branch.Nothing)]
    [InlineData(8082, SiteServer.Branch.Nothing)]
    public void Only_the_two_ports_are_something_and_any_other_is_nothing(int port, SiteServer.Branch expected)
    {
        var ctx = new DefaultHttpContext();
        ctx.Connection.LocalPort = port;
        ctx.Request.Host = new HostString("blog.example.com");
        Assert.Equal(expected, SiteServer.BranchOf(ctx));
    }

    [Theory]
    [InlineData("Blog.Example.com:8081", "blog.example.com")]
    [InlineData("blog.example.com.", "blog.example.com")]
    [InlineData("localhost", "localhost")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Hosts_are_compared_without_case_port_and_trailing_dot(string? raw, string expected) => Assert.Equal(expected, HostNames.Normalize(raw));
}
