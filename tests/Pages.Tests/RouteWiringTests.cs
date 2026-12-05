using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Pages.Proxy;

namespace Pages.Tests;

/// <summary>Publish, take back, rename and delete through the whole app with a real database and the stand-in proxy; the job is stepped by hand.</summary>
public sealed partial class PipelineTests
{
    private async Task SetUpProxy(bool enabled = true, string domain = "example.com")
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Put, "/api/pages-settings", new { domain }, signedIn: true)).StatusCode);
        var put = await Send(HttpMethod.Put, "/api/pages-proxy", new { url = FakeProxy.Address, key = FakeProxy.Key, enabled }, signedIn: true);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
    }

    /// <summary>Steps the job until it has nothing to do right now (it asks to wait).</summary>
    private async Task Pump(bool poll = false)
    {
        var engine = _app.Services.GetRequiredService<RouteEngine>();
        if (poll) _app.Services.GetRequiredService<RouteSignal>().RequestPoll();
        for (var i = 0; i < 50; i++) if (await engine.StepAsync(CancellationToken.None) > TimeSpan.Zero) return;
        Assert.Fail("The job did not come to rest.");
    }

    private async Task<JsonElement> RouteOf(Guid id) => await Json(await Send(HttpMethod.Get, $"/api/sites/{id}/route", signedIn: true));
    private async Task<NpgsqlDataSource> Db() => NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(Admin!) { SearchPath = _schema }.ConnectionString);

    private async Task<List<string>> Removals()
    {
        await using var db = await Db();
        await using var cmd = db.CreateCommand("select host from route_removals order by host");
        await using var r = await cmd.ExecuteReaderAsync();
        var list = new List<string>();
        while (await r.ReadAsync()) list.Add(r.GetString(0));
        return list;
    }

    [Fact(Skip = "rewritten in P1 (the 0.x JSON API is gone)")]
    public async Task Publishing_asks_the_proxy_and_taking_back_is_a_draft_at_once_and_removes_the_route()
    {
        await SetUpProxy();
        var blog = await MakeSite("blog", "<h1>blog live</h1>");
        var published = await Json(await Send(HttpMethod.Post, $"/api/sites/{blog}/publish", signedIn: true));
        Assert.Equal("asked", published.GetProperty("routeState").GetString());
        Assert.Empty(_proxy.Requests);                                                // nothing is sent inside the request of the person
        Assert.True((await RouteOf(blog)).GetProperty("automatic").GetBoolean());

        await Pump();
        Assert.True(_proxy.Routes.ContainsKey("blog.example.com"));
        _proxy.Advance(); _proxy.Advance();
        await Pump(poll: true);
        var active = await RouteOf(blog);
        Assert.Equal(("active", "present"), (active.GetProperty("state").GetString(), active.GetProperty("want").GetString()));
        Assert.True(active.TryGetProperty("certificateUntil", out var until) && until.ValueKind == JsonValueKind.String);
        Assert.Equal("<h1>blog live</h1>", await Text(await Send(HttpMethod.Get, "/", host: "blog.example.com", port: 8081)));

        // taken back: the site stops answering here before the proxy has done anything
        var draft = await Json(await Send(HttpMethod.Post, $"/api/sites/{blog}/unpublish", signedIn: true));
        Assert.Equal("draft", draft.GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, "/", host: "blog.example.com", port: 8081)).StatusCode);
        Assert.Equal("absent", (await RouteOf(blog)).GetProperty("want").GetString());
        Assert.Equal(0, _proxy.Count("DELETE"));
        await Pump();
        Assert.Equal("removing", (await RouteOf(blog)).GetProperty("state").GetString());
        _proxy.Advance();
        await Pump(poll: true);
        var gone = await RouteOf(blog);
        Assert.Equal(("none", "none"), (gone.GetProperty("state").GetString(), gone.GetProperty("want").GetString()));
        Assert.Empty(_proxy.Routes);
    }

    [Fact(Skip = "rewritten in P1 (the 0.x JSON API is gone)")]
    public async Task A_rename_of_a_published_site_removes_the_old_host_and_asks_for_the_new_one_and_a_delete_removes_the_host()
    {
        await SetUpProxy();
        var blog = await MakeSite("blog", "<p>x</p>");
        await Send(HttpMethod.Post, $"/api/sites/{blog}/publish", signedIn: true);
        await Pump();
        Assert.True(_proxy.Routes.ContainsKey("blog.example.com"));

        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Patch, $"/api/sites/{blog}", new { name = "journal" }, signedIn: true)).StatusCode);
        Assert.Equal(["blog.example.com"], await Removals());
        Assert.Equal("asked", (await RouteOf(blog)).GetProperty("state").GetString());
        await Pump();                                                                  // the removal first, then the new ask
        Assert.Equal("removing", _proxy.Routes["blog.example.com"].State);
        Assert.True(_proxy.Routes.ContainsKey("journal.example.com"));
        Assert.Empty(await Removals());

        // the site is deleted: its host is queued and goes, retried until the proxy takes it
        var other = await MakeSite("other", "<p>y</p>");
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Delete, $"/api/sites/{blog}", signedIn: true)).StatusCode);
        Assert.Equal(["journal.example.com"], await Removals());
        _proxy.Always = _ => throw new HttpRequestException("down");
        await Pump();
        Assert.Equal(["journal.example.com"], await Removals());                     // still queued
        _proxy.Always = null;
        _app.Services.GetRequiredService<RouteSignal>().ConfigChanged();              // the backoff is over (the test does not sleep)
        await Pump();
        Assert.Empty(await Removals());
        Assert.Equal("removing", _proxy.Routes["journal.example.com"].State);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, $"/api/sites/{other}", signedIn: true)).StatusCode);
    }

    [Fact(Skip = "rewritten in P1 (the 0.x JSON API is gone)")]
    public async Task Without_the_client_or_with_a_host_that_has_a_port_nothing_is_asked_and_publishing_works_as_before()
    {
        await SetUpProxy(enabled: false);
        var blog = await MakeSite("blog", "<p>x</p>");
        var published = await Json(await Send(HttpMethod.Post, $"/api/sites/{blog}/publish", signedIn: true));
        Assert.Equal("none", published.GetProperty("routeState").GetString());
        Assert.False((await RouteOf(blog)).GetProperty("automatic").GetBoolean());
        await Pump();
        Assert.Empty(_proxy.Requests);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, $"/api/sites/{blog}/route/ask", signedIn: true)).StatusCode);   // no client: nothing to ask

        await SetUpProxy(enabled: true, domain: "localhost:8081");
        var local = await MakeSite("local", "<p>z</p>");
        Assert.Equal("none", (await Json(await Send(HttpMethod.Post, $"/api/sites/{local}/publish", signedIn: true))).GetProperty("routeState").GetString());
        await Pump();
        Assert.Empty(_proxy.Requests);
    }

    [Fact(Skip = "rewritten in P1 (the 0.x JSON API is gone)")]
    public async Task A_refused_route_is_asked_again_only_by_the_owner()
    {
        await SetUpProxy();
        _proxy.Refuse["blog.example.com"] = "name_unavailable";
        var blog = await MakeSite("blog", "<p>x</p>");
        await Send(HttpMethod.Post, $"/api/sites/{blog}/publish", signedIn: true);
        await Pump();
        await Pump(poll: true);
        var refused = await RouteOf(blog);
        Assert.Equal(("refused", "name_unavailable"), (refused.GetProperty("state").GetString(), refused.GetProperty("reason").GetString()));
        Assert.Equal(1, _proxy.Count("PUT"));
        _proxy.Refuse.Clear();
        await Pump(poll: true);
        Assert.Equal(1, _proxy.Count("PUT"));                                          // nobody asks by itself
        var again = await Json(await Send(HttpMethod.Post, $"/api/sites/{blog}/route/ask", signedIn: true));
        Assert.Equal("asked", again.GetProperty("state").GetString());
        await Pump();
        Assert.Equal(2, _proxy.Count("PUT"));
        Assert.True(_proxy.Routes.ContainsKey("blog.example.com"));
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Post, $"/api/sites/{blog}/route/check", signedIn: true)).StatusCode);
    }

    [Fact(Skip = "rewritten in P1 (the 0.x JSON API is gone)")]
    public async Task The_key_is_never_in_an_answer_and_is_stored_encrypted_and_the_audit_does_not_hold_it()
    {
        await SetUpProxy();
        var get = await Text(await Send(HttpMethod.Get, "/api/pages-proxy", signedIn: true));
        var json = JsonDocument.Parse(get).RootElement;
        Assert.True(json.GetProperty("keySet").GetBoolean());
        Assert.Equal("cdy_0123456789", json.GetProperty("keyId").GetString());
        Assert.Equal(FakeProxy.Address, json.GetProperty("url").GetString());
        Assert.DoesNotContain("s3cret", get);
        var put = await Text(await Send(HttpMethod.Put, "/api/pages-proxy", new { url = FakeProxy.Address, enabled = true }, signedIn: true));      // no new key: kept
        Assert.DoesNotContain("s3cret", put);
        Assert.True(JsonDocument.Parse(put).RootElement.GetProperty("keySet").GetBoolean());
        await using var db = await Db();
        await using (var cmd = db.CreateCommand("select value from instance_settings where key = 'pages.proxy.key'"))
        {
            var stored = (string)(await cmd.ExecuteScalarAsync())!;
            Assert.DoesNotContain("s3cret", stored);
            Assert.DoesNotContain("cdy_", stored);
        }
        await using (var cmd = db.CreateCommand("select coalesce(string_agg(coalesce(detail, '') || event, ' '), '') from account_audit"))
            Assert.DoesNotContain("s3cret", (string)(await cmd.ExecuteScalarAsync())!);
        await using (var cmd = db.CreateCommand("select count(*) from account_audit where event = 'pages.proxy'"))
            Assert.Equal(2L, (long)(await cmd.ExecuteScalarAsync())!);
        // not reachable through the generic settings door, and a bad address or key is refused
        Assert.DoesNotContain("s3cret", await Text(await Send(HttpMethod.Get, "/api/instance-settings", signedIn: true)));
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, "/api/pages-proxy", new { url = "ftp://x.example.com", enabled = false }, signedIn: true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, "/api/pages-proxy", new { url = FakeProxy.Address, key = "short", enabled = false }, signedIn: true)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, "/api/pages-proxy")).StatusCode);                              // behind the guard
    }

    [Fact(Skip = "rewritten in P1 (the 0.x JSON API is gone)")]
    public async Task The_test_button_reads_the_grant_and_tells_a_wrong_key_without_a_401()
    {
        await SetUpProxy();
        var ok = await Json(await Send(HttpMethod.Post, "/api/pages-proxy/test", signedIn: true));
        Assert.Equal((5, 0, "Pages"), (ok.GetProperty("max").GetInt32(), ok.GetProperty("used").GetInt32(), ok.GetProperty("label").GetString()));
        Assert.Equal("Bearer " + FakeProxy.Key, _proxy.Requests.Last().Authorization);
        Assert.Equal(FakeProxy.Door + "/grant", _proxy.Requests.Last().Path);
        _proxy.Always = _ => FakeProxy.Status(401);
        var bad = await Send(HttpMethod.Post, "/api/pages-proxy/test", signedIn: true);
        Assert.Equal(HttpStatusCode.Conflict, bad.StatusCode);
        Assert.Equal("proxy.key_refused", (await Json(bad)).GetProperty("error").GetString());
        _proxy.Always = _ => throw new HttpRequestException("down");
        Assert.Equal("proxy.unreachable", (await Json(await Send(HttpMethod.Post, "/api/pages-proxy/test", signedIn: true))).GetProperty("error").GetString());
    }
}
