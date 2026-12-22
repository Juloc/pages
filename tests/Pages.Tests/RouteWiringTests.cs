using Base.Core;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Pages.Proxy;
using Pages.Settings;
using Pages.Sites;

namespace Pages.Tests;

/// <summary>Publish, take back, rename and delete through the services with a real database and the stand-in proxy; the job is stepped by hand.</summary>
public sealed partial class PipelineTests
{
    private async Task SetUpProxy(bool enabled = true, string domain = "example.com")
    {
        await Settings(domain, "");
        Ok(await Run(Svc<ChangeProxyKey>(), new ProxyKeyRequest(FakeProxy.Key)));
        Ok(await Run(Svc<UpdateProxySettings>(), new ProxySettingsRequest(FakeProxy.Address, enabled)));
    }

    /// <summary>Steps the job until it has nothing to do right now (it asks to wait).</summary>
    private async Task Pump(bool poll = false)
    {
        var engine = Svc<RouteEngine>();
        if (poll) Svc<RouteSignal>().RequestPoll();
        for (var i = 0; i < 50; i++) if (await engine.StepAsync(CancellationToken.None) > TimeSpan.Zero) return;
        Assert.Fail("The job did not come to rest.");
    }

    private async Task<RouteInfo> RouteOf(Guid id) => Ok(await Run(Svc<ReadRoute>(), id));

    private async Task<List<string>> Removals()
    {
        await using var db = await Db();
        await using var cmd = db.CreateCommand("select host from route_removals order by host");
        await using var r = await cmd.ExecuteReaderAsync();
        var list = new List<string>();
        while (await r.ReadAsync()) list.Add(r.GetString(0));
        return list;
    }

    [Fact]
    public async Task Publishing_asks_the_proxy_and_taking_back_is_a_draft_at_once_and_removes_the_route()
    {
        await SetUpProxy();
        var blog = await MakeSite("blog", "<h1>blog live</h1>");
        var published = Ok(await Run(Svc<PublishSite>(), blog));
        Assert.Equal("asked", published.RouteState);
        Assert.Empty(_proxy.Requests);                                                // nothing is sent inside the request of the person
        Assert.True((await RouteOf(blog)).Automatic);

        await Pump();
        Assert.True(_proxy.Routes.ContainsKey("blog.example.com"));
        _proxy.Advance(); _proxy.Advance();
        await Pump(poll: true);
        var active = await RouteOf(blog);
        Assert.Equal(("active", "present"), (active.State, active.Want));
        Assert.NotNull(active.CertificateUntil);
        Assert.Equal("<h1>blog live</h1>", await Text(await Http("/", "blog.example.com", 8081)));

        // taken back: the site stops answering here before the proxy has done anything
        Assert.Equal("draft", Ok(await Run(Svc<UnpublishSite>(), blog)).State);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await Http("/", "blog.example.com", 8081)).StatusCode);
        Assert.Equal("absent", (await RouteOf(blog)).Want);
        Assert.Equal(0, _proxy.Count("DELETE"));
        await Pump();
        Assert.Equal("removing", (await RouteOf(blog)).State);
        _proxy.Advance();
        await Pump(poll: true);
        var gone = await RouteOf(blog);
        Assert.Equal(("none", "none"), (gone.State, gone.Want));
        Assert.Empty(_proxy.Routes);
    }

    [Fact]
    public async Task A_rename_of_a_published_site_removes_the_old_host_and_asks_for_the_new_one_and_a_delete_removes_the_host()
    {
        await SetUpProxy();
        var blog = await MakeSite("blog", "<p>x</p>");
        await Publish(blog);
        await Pump();
        Assert.True(_proxy.Routes.ContainsKey("blog.example.com"));

        Ok(await Run(Svc<RenameSite>(), new RenameRequest(blog, "journal")));
        Assert.Equal(["blog.example.com"], await Removals());
        Assert.Equal("asked", (await RouteOf(blog)).State);
        await Pump();                                                                  // the removal first, then the new ask
        Assert.Equal("removing", _proxy.Routes["blog.example.com"].State);
        Assert.True(_proxy.Routes.ContainsKey("journal.example.com"));
        Assert.Empty(await Removals());

        // the site is deleted: its host is queued and goes, retried until the proxy takes it
        var other = await MakeSite("other", "<p>y</p>");
        Ok(await Run(Svc<DeleteSite>(), blog));
        Assert.Equal(["journal.example.com"], await Removals());
        _proxy.Always = _ => throw new HttpRequestException("down");
        await Pump();
        Assert.Equal(["journal.example.com"], await Removals());                     // still queued
        _proxy.Always = null;
        Svc<RouteSignal>().ConfigChanged();                                            // the backoff is over (the test does not sleep)
        await Pump();
        Assert.Empty(await Removals());
        Assert.Equal("removing", _proxy.Routes["journal.example.com"].State);
        Ok(await Run(Svc<ReadSiteRow>(), other));
    }

    [Fact]
    public async Task Without_the_client_or_with_a_host_that_has_a_port_nothing_is_asked_and_publishing_works_as_before()
    {
        await SetUpProxy(enabled: false);
        var blog = await MakeSite("blog", "<p>x</p>");
        Assert.Equal("none", Ok(await Run(Svc<PublishSite>(), blog)).RouteState);
        Assert.False((await RouteOf(blog)).Automatic);
        await Pump();
        Assert.Empty(_proxy.Requests);
        Refused(await Run(Svc<AskRouteAgain>(), blog), "proxy.not_configured");            // no client: nothing to ask

        await SetUpProxy(enabled: true, domain: "localhost:8081");
        var local = await MakeSite("local", "<p>z</p>");
        Assert.Equal("none", Ok(await Run(Svc<PublishSite>(), local)).RouteState);
        await Pump();
        Assert.Empty(_proxy.Requests);
    }

    [Fact]
    public async Task A_refused_route_is_asked_again_only_by_the_owner()
    {
        await SetUpProxy();
        _proxy.Refuse["blog.example.com"] = "name_unavailable";
        var blog = await MakeSite("blog", "<p>x</p>");
        await Publish(blog);
        await Pump();
        await Pump(poll: true);
        var refused = await RouteOf(blog);
        Assert.Equal(("refused", "name_unavailable"), (refused.State, refused.Reason));
        Assert.Equal(1, _proxy.Count("PUT"));
        _proxy.Refuse.Clear();
        await Pump(poll: true);
        Assert.Equal(1, _proxy.Count("PUT"));                                          // nobody asks by itself
        Assert.Equal("asked", Ok(await Run(Svc<AskRouteAgain>(), blog)).State);
        await Pump();
        Assert.Equal(2, _proxy.Count("PUT"));
        Assert.True(_proxy.Routes.ContainsKey("blog.example.com"));
        Ok(await Run(Svc<CheckRoute>(), blog));
    }

    [Fact]
    public async Task The_key_is_never_in_an_answer_and_is_stored_encrypted_and_the_audit_does_not_hold_it_and_changing_it_is_a_step_up()
    {
        // the key needs a fresh proof; the address and the switch do not carry the key
        Refused(await Run(Svc<ChangeProxyKey>(), new ProxyKeyRequest(FakeProxy.Key), confirmed: false), "stepup.needed");
        await SetUpProxy();
        var read = Ok(await Run(Svc<ReadProxySettings>(), default));
        Assert.True(read.KeySet);
        Assert.Equal("cdy_0123456789", read.KeyId);
        Assert.Equal(FakeProxy.Address, read.Url);
        Assert.DoesNotContain("s3cret", System.Text.Json.JsonSerializer.Serialize(read));
        var put = Ok(await Run(Svc<UpdateProxySettings>(), new ProxySettingsRequest(FakeProxy.Address, true)));      // no new key: kept
        Assert.True(put.KeySet);
        Assert.DoesNotContain("s3cret", System.Text.Json.JsonSerializer.Serialize(put));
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
            Assert.Equal(3L, (long)(await cmd.ExecuteScalarAsync())!);              // the key, the address, the address again
        // a bad address or key is refused, and the service of the key is a secret (never a tool)
        Assert.Equal(ErrorKind.Invalid, (await Run(Svc<UpdateProxySettings>(), new ProxySettingsRequest("ftp://x.example.com", false))).Error!.Kind);
        Assert.Equal(ErrorKind.Invalid, (await Run(Svc<ChangeProxyKey>(), new ProxyKeyRequest("short"))).Error!.Kind);
        Assert.True(Svc<ChangeProxyKey>().Info.Secret);
        Refused(await Run(Svc<ReadProxySettings>(), default, signedIn: false), "auth.none");                         // behind the guard
    }

    [Fact]
    public async Task A_new_server_drops_the_key_and_the_switch_and_a_new_path_keeps_them()
    {
        await SetUpProxy();
        // only the path changes: the key stays and so does the switch
        var kept = Ok(await Run(Svc<UpdateProxySettings>(), new ProxySettingsRequest(FakeProxy.Address + "/x", true)));
        Assert.True(kept.KeySet);
        Assert.True(kept.Enabled);
        // the host changes: no key goes there
        var moved = Ok(await Run(Svc<UpdateProxySettings>(), new ProxySettingsRequest("http://other.test" + FakeProxy.Door, true)));
        Assert.False(moved.KeySet);
        Assert.False(moved.Enabled);
        Assert.Equal("http://other.test" + FakeProxy.Door, moved.Url);
        Refused(await Run(Svc<TestProxy>(), default), "proxy.not_configured");
        var blog = await MakeSite("blog", "<p>x</p>");
        await Publish(blog);
        await Pump();
        Assert.DoesNotContain(_proxy.Requests, r => r.Authority == "other.test");
        Assert.DoesNotContain(_proxy.Requests, r => r.Authorization is not null && r.Authority != "proxy.test");
        await using var db = await Db();
        await using (var cmd = db.CreateCommand("select count(*) from instance_settings where key = 'pages.proxy.key'"))
            Assert.Equal(0L, (long)(await cmd.ExecuteScalarAsync())!);
        await using (var cmd = db.CreateCommand("select count(*) from account_audit where event = 'pages.proxy' and detail like '%key=dropped%'"))
            Assert.Equal(1L, (long)(await cmd.ExecuteScalarAsync())!);
        // a scheme or a port counts as another server too
        Ok(await Run(Svc<ChangeProxyKey>(), new ProxyKeyRequest(FakeProxy.Key)));
        Assert.False(Ok(await Run(Svc<UpdateProxySettings>(), new ProxySettingsRequest("https://other.test" + FakeProxy.Door, false))).KeySet);
        Ok(await Run(Svc<ChangeProxyKey>(), new ProxyKeyRequest(FakeProxy.Key)));
        Assert.False(Ok(await Run(Svc<UpdateProxySettings>(), new ProxySettingsRequest("https://other.test:8443" + FakeProxy.Door, false))).KeySet);
    }

    [Fact]
    public async Task The_test_button_reads_the_grant_and_tells_a_wrong_key_without_a_lost_session()
    {
        await SetUpProxy();
        var ok = Ok(await Run(Svc<TestProxy>(), default));
        Assert.Equal((5, 0, "Pages"), (ok.Max, ok.Used, ok.Label));
        Assert.Equal("Bearer " + FakeProxy.Key, _proxy.Requests.Last().Authorization);
        Assert.Equal(FakeProxy.Door + "/grant", _proxy.Requests.Last().Path);
        _proxy.Always = _ => FakeProxy.Status(401);
        var bad = await Run(Svc<TestProxy>(), default);
        Assert.Equal(ErrorKind.Conflict, bad.Error!.Kind);                              // a conflict, never a 401 (the page would read it as a lost session)
        Assert.Equal("proxy.key_refused", bad.Error.Code);
        _proxy.Always = _ => throw new HttpRequestException("down");
        Refused(await Run(Svc<TestProxy>(), default), "proxy.unreachable");
    }
}
