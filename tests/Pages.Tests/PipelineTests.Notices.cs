using Base.Web.Notifications;
using Base.Web.Settings;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Pages.Proxy;
using Pages.Sites;

namespace Pages.Tests;

/// <summary>The notices of an address that was refused and of a certificate that does not come: once per event, also after a restart, only to the owner, never for the person's own act.</summary>
public sealed partial class PipelineTests
{
    private Task<TimeSpan> Notices() => Svc<RouteNotices>().SendAsync(CancellationToken.None);

    private async Task<List<(Guid Person, string Kind, string Title, string Link)>> Told()
    {
        await using var db = await Db();
        await using var cmd = db.CreateCommand("select user_id, kind, title, link from notifications where kind like 'site.%' order by id");
        await using var r = await cmd.ExecuteReaderAsync();
        var list = new List<(Guid, string, string, string)>();
        while (await r.ReadAsync()) list.Add((r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3)));
        return list;
    }

    private async Task Sql(string sql, params object[] args)
    {
        await using var db = await Db();
        await using var cmd = db.CreateCommand(sql);
        foreach (var a in args) cmd.Parameters.Add(new NpgsqlParameter { Value = a });
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task A_refused_address_is_told_once_over_several_rounds_and_after_a_restart()
    {
        await SetUpProxy();
        var blog = await MakeSite("blog", "<p>x</p>");
        await Publish(blog);
        await Pump();
        _proxy.Routes["blog.example.com"].State = "refused";
        _proxy.Routes["blog.example.com"].Reason = "apply_failed";
        for (var i = 0; i < 3; i++) { await Pump(poll: true); await Notices(); }
        var (person, kind, title, link) = Assert.Single(await Told());
        Assert.Equal(("site.address.refused", "Adresse für blog abgelehnt", $"/sites/{blog:D}/address"), (kind, title, link));
        await using (var db = await Db())
        await using (var cmd = db.CreateCommand("select user_id from sites where name = 'blog'"))
            Assert.Equal(person, await cmd.ExecuteScalarAsync());

        // a restart: new objects with nothing in memory, the same database
        var routes = new RouteStore(Svc<NpgsqlDataSource>(), Svc<SettingsStore>());
        var engine = new RouteEngine(routes, Svc<IProxyClient>(), Svc<IProxyConfigSource>(), new ProxyStatus(), new RouteSignal(), TimeProvider.System);
        var notices = new RouteNotices(Svc<NpgsqlDataSource>(), routes, Svc<Notifier>(), Svc<Base.Ui.TextCatalog>(), TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<RouteNotices>.Instance);
        for (var i = 0; i < 5; i++) await engine.StepAsync(CancellationToken.None);
        await notices.SendAsync(CancellationToken.None);
        Assert.Single(await Told());
    }

    [Fact]
    public async Task What_the_person_does_themselves_sends_nothing()
    {
        await SetUpProxy();
        var gone = await MakeSite("gone", "<p>x</p>");
        var back = await MakeSite("back", "<p>x</p>");
        var removed = await MakeSite("removed", "<p>x</p>");
        foreach (var id in new[] { gone, back, removed }) await Publish(id);
        await Pump();
        Ok(await Run(Svc<UnpublishSite>(), back));
        Ok(await Run(Svc<DeleteSite>(), gone));
        _proxy.Routes.Remove("removed.example.com");            // taken away at the proxy by hand
        for (var i = 0; i < 3; i++) { _proxy.Advance(); await Pump(poll: true); await Notices(); }
        Assert.Equal("removed_by_owner", (await RouteOf(removed)).Reason);
        Assert.Empty(await Told());
    }

    [Fact]
    public async Task A_certificate_pending_for_an_hour_is_told_once_and_one_of_59_minutes_not_yet()
    {
        await SetUpProxy();
        var blog = await MakeSite("blog", "<p>x</p>");
        await Publish(blog);
        await Pump();
        _proxy.Advance();                                        // asked becomes cert_pending
        await Pump(poll: true);
        Assert.Equal("cert_pending", (await RouteOf(blog)).State);

        await Sql("update sites set route_cert_since = now() - interval '59 minutes' where id = $1", blog);
        var wait = await Notices();
        Assert.Empty(await Told());
        Assert.InRange(wait, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(1));
        await Pump(poll: true);                                   // a later round keeps the start of the wait
        await Sql("update sites set route_cert_since = route_cert_since - interval '2 minutes' where id = $1", blog);
        await Notices();
        var (_, kind, title, link) = Assert.Single(await Told());
        Assert.Equal(("site.certificate", "Zertifikat für blog fehlt seit 1 Stunde", $"/sites/{blog:D}/address"), (kind, title, link));

        await Pump(poll: true);
        Assert.Equal(TimeSpan.MaxValue, await Notices());
        Assert.Single(await Told());

        // it works again: no notice of its own
        _proxy.Advance();
        await Pump(poll: true);
        await Notices();
        Assert.Equal("active", (await RouteOf(blog)).State);
        Assert.Single(await Told());
    }
}
