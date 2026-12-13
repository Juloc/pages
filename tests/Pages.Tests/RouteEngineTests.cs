using System.Net;
using Base.Core;
using Pages.Proxy;

namespace Pages.Tests;

/// <summary>The sites and the removals in memory, with the same rules as the SQL of <see cref="RouteStore"/> (the SQL itself is run by the pipeline tests).</summary>
public sealed class MemoryRouteStore : IRouteStore
{
    public sealed class Row
    {
        public Guid Id = Guid.NewGuid(); public string Name = ""; public string Want = "none", State = "none"; public string? Note;
        public DateTimeOffset? Since, CertUntil; public DateTimeOffset UpdatedAt;
    }
    public string? Domain { get; set; } = "example.com";
    public List<Row> Sites { get; } = [];
    public Dictionary<string, DateTimeOffset?> Removals { get; } = new(StringComparer.Ordinal);

    public Row Ask(string name) { var r = new Row { Name = name, Want = "present", State = "asked", UpdatedAt = DateTimeOffset.UtcNow.AddMilliseconds(Sites.Count) }; Sites.Add(r); return r; }
    public Row Site(string name) => Sites.Single(s => s.Name == name);
    /// <summary>What SiteStore does when a site is taken back.</summary>
    public void Unpublish(string name) { var r = Site(name); r.Want = r.State == "none" ? "none" : "absent"; }

    /// <summary>What SiteStore does when a published site is renamed: the new name asks again.</summary>
    public void Rename(string from, string to) { var r = Site(from); (r.Name, r.Want, r.State, r.Note, r.Since, r.CertUntil) = (to, "present", "asked", null, null, null); }

    public Task<string?> DomainAsync(CancellationToken ct) => Task.FromResult(Domain);

    public Task<RouteWork?> NextChangeAsync(DateTimeOffset now, bool deletes, CancellationToken ct)
    {
        if (deletes)
        {
            if (Removals.Where(r => r.Value is null || r.Value <= now).Select(r => r.Key).FirstOrDefault() is { } host) return Task.FromResult<RouteWork?>(new(WorkKind.DeleteRemoval, host, null));
            foreach (var s in Sites.Where(s => s.Want == "absent" && s.State != "removing").OrderBy(s => s.UpdatedAt).ToList())
            {
                if (RouteHosts.Of(s.Name, Domain) is { } h) return Task.FromResult<RouteWork?>(new(WorkKind.DeleteSite, h, s.Id));
                s.Want = s.State = "none";
            }
        }
        foreach (var s in Sites.Where(s => s.Want == "present" && s.Since is null).OrderBy(s => s.UpdatedAt).ToList())
        {
            if (RouteHosts.Of(s.Name, Domain) is { } h) return Task.FromResult<RouteWork?>(new(WorkKind.Put, h, s.Id, s.Name));
            s.Want = s.State = "none";
        }
        return Task.FromResult<RouteWork?>(null);
    }

    public Task<IReadOnlyList<TrackedSite>> TrackedAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<TrackedSite>>(Sites.Where(s => s.Want != "none" || s.State == "removing").Select(s => new TrackedSite(s.Id, s.Name, s.Want, s.State, s.Since)).ToList());

    private Row By(Guid id) => Sites.Single(s => s.Id == id);
    public Task SetAnswerAsync(Guid id, string name, ProxyRoute route, DateTimeOffset now, CancellationToken ct)
    {
        var s = By(id);
        if (s.Want != "present" || s.Name != name) return Task.CompletedTask;
        (s.State, s.Note, s.Since, s.CertUntil) = (route.State, route.Reason, route.Since ?? now, route.Certificate is { State: "valid" } c ? c.NotAfter : null);
        return Task.CompletedTask;
    }
    public Task SetRefusedAsync(Guid id, string name, string reason, DateTimeOffset now, CancellationToken ct)
    {
        var s = By(id);
        if (s.Want == "present" && s.Name == name) (s.State, s.Note, s.Since, s.CertUntil) = ("refused", reason, now, null);
        return Task.CompletedTask;
    }
    public Task SetRemovingAsync(Guid id, DateTimeOffset now, CancellationToken ct) { var s = By(id); if (s.Want == "absent") (s.State, s.Note) = ("removing", null); return Task.CompletedTask; }
    public Task FinishRemovalAsync(Guid id, CancellationToken ct) { var s = By(id); if (s.Want != "present") (s.State, s.Want, s.Note, s.Since) = ("none", "none", null, null); return Task.CompletedTask; }
    public Task RemovalDoneAsync(string host, CancellationToken ct) { Removals.Remove(host); return Task.CompletedTask; }
    public Task RemovalLaterAsync(string host, DateTimeOffset at, CancellationToken ct) { Removals[host] = at; return Task.CompletedTask; }
    public Task<HeldDeletes> HeldDeletesAsync(DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult(new HeldDeletes(Sites.Any(s => s.Want == "absent" && s.State != "removing"), Removals.Values.Where(v => v > now).Min()));
}

/// <summary>The job's logic against the stand-in and a clock that only moves when told to: no real waiting.</summary>
public sealed class RouteEngineTests
{
    private readonly FakeProxy _proxy = new();
    private readonly FakeConfig _config = FakeConfig.Active();
    private readonly MemoryRouteStore _store = new();
    private readonly ManualTime _clock = new(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
    private readonly ProxyStatus _status = new();
    private readonly RouteSignal _signal = new();
    private readonly RouteEngine _engine;

    public RouteEngineTests() => _engine = new RouteEngine(_store, _proxy.Client(_config), _config, _status, _signal, _clock);

    /// <summary>Runs the job for this long of the clock's time, the proxy living on (<paramref name="advanceProxyEvery"/>), and returns the delays it asked for.</summary>
    private async Task<List<TimeSpan>> Run(TimeSpan span, TimeSpan? advanceProxyEvery = null)
    {
        var end = _clock.GetUtcNow() + span;
        var nextAdvance = _clock.GetUtcNow() + (advanceProxyEvery ?? TimeSpan.MaxValue / 4);
        var delays = new List<TimeSpan>();
        for (var i = 0; i < 20000 && _clock.GetUtcNow() < end; i++)
        {
            var d = await _engine.StepAsync(CancellationToken.None);
            delays.Add(d);
            if (d > TimeSpan.Zero) _clock.Advance(d < end - _clock.GetUtcNow() ? d : end - _clock.GetUtcNow());
            if (_clock.GetUtcNow() >= nextAdvance) { _proxy.Advance(); nextAdvance += advanceProxyEvery!.Value; }
        }
        return delays;
    }

    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    [Fact]
    public async Task A_publish_is_asked_once_and_followed_to_active_with_the_certificate()
    {
        var blog = _store.Ask("blog");
        await Run(TimeSpan.FromMinutes(3), advanceProxyEvery: TimeSpan.FromSeconds(20));
        Assert.Equal("active", blog.State);
        Assert.NotNull(blog.CertUntil);
        Assert.Equal(1, _proxy.Count("PUT"));                                       // idempotent by host: asked once, then only polled
        Assert.All(_proxy.Requests.Where(r => r.Method != "PUT"), r => Assert.Equal(FakeProxy.Door + "/routes", r.Path));
        var put = _proxy.Requests.Single(r => r.Method == "PUT");
        Assert.Equal(FakeProxy.Door + "/routes/blog.example.com", put.Path);
        Assert.Equal("{\"protected\":false}", put.Body);
        Assert.All(_proxy.Requests, r => Assert.Equal("Bearer " + FakeProxy.Key, r.Authorization));
    }

    [Fact]
    public async Task A_rename_during_the_ask_is_not_taken_for_a_refusal_and_the_new_name_is_asked()
    {
        _store.Ask("a");
        _proxy.During = (m, path) => { if (m == "PUT" && path.EndsWith("/a.example.com")) _store.Rename("a", "b"); };
        await Run(TimeSpan.FromMinutes(3), advanceProxyEvery: TimeSpan.FromSeconds(20));
        Assert.Equal(1, _proxy.Requests.Count(r => r.Method == "PUT" && r.Path.EndsWith("/b.example.com")));
        Assert.Contains(_store.Site("b").State, new[] { "asked", "cert_pending", "active" });
        Assert.NotEqual("removed_by_owner", _store.Site("b").Note);
    }

    [Fact]
    public async Task A_rename_during_the_list_is_not_taken_for_a_route_removed_by_the_owner()
    {
        var a = _store.Ask("a");
        await Run(TimeSpan.FromSeconds(10));                                        // asked, answered, a is in the list
        Assert.NotNull(a.Since);
        _proxy.Routes.Remove("a.example.com");                                      // the list will not hold it
        _proxy.During = (m, path) => { if (m == "GET" && path.EndsWith("/routes")) { _proxy.During = null; _store.Rename("a", "b"); } };
        _signal.RequestPoll();
        await Run(TimeSpan.FromMinutes(3), advanceProxyEvery: TimeSpan.FromSeconds(20));
        Assert.Equal(1, _proxy.Requests.Count(r => r.Method == "PUT" && r.Path.EndsWith("/b.example.com")));
        Assert.NotEqual("removed_by_owner", _store.Site("b").Note);
        Assert.NotEqual("refused", _store.Site("b").State);
    }

    [Fact]
    public async Task A_refusal_is_kept_and_never_asked_again_also_when_the_owner_removed_the_route()
    {
        _proxy.Refuse["blog.example.com"] = "name_unavailable";
        var blog = _store.Ask("blog");
        await Run(TimeSpan.FromHours(2));
        Assert.Equal(("refused", "name_unavailable"), (blog.State, blog.Note));
        Assert.Equal(1, _proxy.Count("PUT"));

        // asked, live, and then the owner deletes the route at the proxy: the next look says so, and nothing is asked again
        var shop = _store.Ask("shop");
        await Run(TimeSpan.FromMinutes(5), advanceProxyEvery: TimeSpan.FromSeconds(10));
        Assert.Equal("active", shop.State);
        _proxy.Routes.Remove("shop.example.com");
        await Run(TimeSpan.FromMinutes(25));
        Assert.Equal(("refused", "removed_by_owner"), (shop.State, shop.Note));
        Assert.Equal(2, _proxy.Count("PUT"));                                       // blog and shop, each once, and never again
        // "Ask again" is the owner's: it sets the wish back to "not asked yet", and the next step asks
        shop.State = "asked"; shop.Since = null; shop.Note = null;
        await Run(TimeSpan.FromSeconds(30));
        Assert.Equal(3, _proxy.Count("PUT"));
    }

    [Fact]
    public async Task A_429_pauses_the_whole_client_for_retry_after_changes_no_state_and_loses_nothing()
    {
        var blog = _store.Ask("blog");
        _proxy.Script(_ => FakeProxy.Status(429, 120));
        var delays = await Run(TimeSpan.FromSeconds(100));
        Assert.Single(_proxy.Requests);                                      // nothing else was sent during the pause (also no poll)
        Assert.Equal(("asked", null), (blog.State, blog.Note));
        Assert.Null(blog.Since);                                                     // the ask is still wanted
        Assert.Contains(delays, d => d >= TimeSpan.FromSeconds(115));
        await Run(TimeSpan.FromSeconds(60));
        Assert.Equal(2, _proxy.Count("PUT"));                                        // the refused try and the one that worked
        Assert.True(_proxy.Routes.ContainsKey("blog.example.com"));
        Assert.NotNull(blog.Since);
    }

    [Fact]
    public void A_later_is_at_least_a_second_and_at_most_five_minutes_but_a_delete_keeps_its_hour()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), RouteTimes.Later(TimeSpan.Zero, false));
        Assert.Equal(TimeSpan.FromMinutes(5), RouteTimes.Later(TimeSpan.FromHours(1), false));
        Assert.Equal(TimeSpan.FromHours(1), RouteTimes.Later(TimeSpan.FromHours(1), true));
    }

    [Fact]
    public async Task A_refused_key_stops_the_client_until_the_settings_change()
    {
        _config.Value = _config.Value with { Key = "cdy_0123456789_wrongwrongwrongwrong" };
        var blog = _store.Ask("blog");
        await Run(TimeSpan.FromHours(1));
        Assert.Single(_proxy.Requests);                                      // one try, then silence
        Assert.True(_status.KeyRefused);
        Assert.Equal("key", _status.Read(_clock.GetUtcNow()).Trouble);
        Assert.Equal(("asked", null), (blog.State, blog.Note));                      // nothing about the site changed
        _config.Value = _config.Value with { Key = FakeProxy.Key };
        _signal.ConfigChanged();
        await Run(TimeSpan.FromSeconds(30));
        Assert.False(_status.KeyRefused);
        Assert.True(_proxy.Routes.ContainsKey("blog.example.com"));
    }

    [Fact]
    public async Task An_unreachable_proxy_keeps_the_last_state_and_is_tried_with_a_backoff()
    {
        var blog = _store.Ask("blog");
        await Run(TimeSpan.FromMinutes(3), advanceProxyEvery: TimeSpan.FromSeconds(20));
        Assert.Equal("active", blog.State);
        _proxy.Always = _ => throw new HttpRequestException("down");
        _signal.RequestPoll();
        var delays = await Run(TimeSpan.FromMinutes(12));
        Assert.Equal("active", blog.State);                                          // the last known state stays
        var waits = delays.Where(d => d > TimeSpan.Zero).Take(4).ToList();
        Assert.Equal([TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5)], waits);
        var snap = _status.Read(_clock.GetUtcNow());
        Assert.Equal("unreachable", snap.Trouble);
        Assert.NotNull(snap.LastGood);
        // and it recovers
        _proxy.Always = null;
        await Run(TimeSpan.FromMinutes(6));
        Assert.Null(_status.Read(_clock.GetUtcNow()).Trouble);
    }

    [Fact]
    public async Task A_host_with_a_port_is_never_sent_and_a_site_without_domain_neither()
    {
        _store.Domain = "localhost:8081";
        var a = _store.Ask("blog");
        await Run(TimeSpan.FromMinutes(1));
        _store.Domain = null;
        _store.Ask("shop");
        await Run(TimeSpan.FromMinutes(1));
        Assert.Empty(_proxy.Requests);
        Assert.Equal("none", a.State);
        Assert.False(HttpProxyClient.IsAskable("blog.localhost:8081"));
        Assert.False(HttpProxyClient.IsAskable("blog"));
        var direct = await _proxy.Client(_config).PutAsync("blog.localhost:8081", CancellationToken.None);   // the client itself refuses, too
        Assert.Equal(ProxyOutcome.Invalid, direct.Outcome);
        Assert.Empty(_proxy.Requests);
    }

    [Fact]
    public async Task Taking_a_site_back_deletes_the_route_and_follows_the_removal_to_the_end()
    {
        var blog = _store.Ask("blog");
        await Run(TimeSpan.FromMinutes(3), advanceProxyEvery: TimeSpan.FromSeconds(20));
        Assert.Equal("active", blog.State);
        _store.Unpublish("blog");
        await Run(TimeSpan.FromSeconds(30));
        Assert.Equal("removing", blog.State);
        Assert.Equal(1, _proxy.Count("DELETE"));
        await Run(TimeSpan.FromMinutes(2), advanceProxyEvery: TimeSpan.FromSeconds(20));
        Assert.Equal(("none", "none"), (blog.State, blog.Want));
        Assert.Empty(_proxy.Routes);
        Assert.Equal(1, _proxy.Count("DELETE"));
    }

    [Fact]
    public async Task Taking_back_a_site_whose_ask_has_no_answer_yet_still_sends_a_delete()
    {
        var blog = _store.Ask("blog");                  // route_since is null: a PUT may have reached the proxy
        _proxy.Routes["blog.example.com"] = new FakeProxy.Held("blog.example.com") { State = "active", Cert = true };
        _store.Unpublish("blog");
        Assert.Equal("absent", blog.Want);
        await Run(TimeSpan.FromMinutes(3), advanceProxyEvery: TimeSpan.FromSeconds(20));
        Assert.Equal(1, _proxy.Count("DELETE"));
        Assert.Empty(_proxy.Routes);
        Assert.Equal(("none", "none"), (blog.State, blog.Want));
    }

    [Fact]
    public async Task A_removal_of_a_renamed_or_deleted_site_is_retried_until_the_proxy_takes_it()
    {
        _proxy.Routes["old.example.com"] = new FakeProxy.Held("old.example.com") { State = "active", Cert = true };
        _store.Removals["old.example.com"] = null;
        _proxy.Always = _ => throw new HttpRequestException("down");
        await Run(TimeSpan.FromMinutes(2));
        Assert.Contains("old.example.com", _store.Removals.Keys);                    // still queued
        Assert.True(_proxy.Count("DELETE") >= 2);
        _proxy.Always = null;
        await Run(TimeSpan.FromMinutes(6));
        Assert.Empty(_store.Removals);                                               // 202 took it
        Assert.Equal("removing", _proxy.Routes["old.example.com"].State);
        // gone already (204) and not ours (404) count as done, too
        _store.Removals["gone.example.com"] = null;
        _store.Removals["foreign.example.com"] = null;
        _proxy.Script(_ => FakeProxy.Status(404));
        await Run(TimeSpan.FromMinutes(1));
        Assert.Empty(_store.Removals);
    }

    [Fact]
    public async Task A_daily_limit_on_delete_keeps_the_removal_queued_for_the_hour_and_does_not_stop_asking()
    {
        _store.Removals["old.example.com"] = null;
        _proxy.DeleteLimit = 3600;
        _store.Ask("blog");
        await Run(TimeSpan.FromMinutes(59));
        Assert.Equal(1, _proxy.Count("DELETE"));                                     // asked once, then waiting
        Assert.Contains("old.example.com", _store.Removals.Keys);
        Assert.True(_proxy.Routes.ContainsKey("blog.example.com"));                 // an ask goes through meanwhile
        _proxy.DeleteLimit = null;
        await Run(TimeSpan.FromMinutes(3));
        Assert.Equal(2, _proxy.Count("DELETE"));
        Assert.Empty(_store.Removals);
    }

    [Fact]
    public async Task A_held_delete_wakes_the_job_when_the_limit_ends_and_does_not_wait_for_the_slow_poll()
    {
        _store.Removals["old.example.com"] = null;                                   // no site tracked: the poll would be idle (10 minutes)
        _proxy.DeleteLimit = 60;
        await _engine.StepAsync(CancellationToken.None);                 // the delete is answered 429
        Assert.Equal(1, _proxy.Count("DELETE"));
        var wait = await _engine.StepAsync(CancellationToken.None);
        Assert.True(wait > TimeSpan.Zero && wait <= TimeSpan.FromSeconds(60), wait.ToString());
        _proxy.DeleteLimit = null;
        await Run(TimeSpan.FromSeconds(61));
        Assert.Equal(2, _proxy.Count("DELETE"));
        Assert.Empty(_store.Removals);
    }

    [Fact]
    public async Task A_taken_back_site_with_a_held_delete_is_woken_too()
    {
        var blog = _store.Ask("blog");
        await Run(TimeSpan.FromSeconds(10));
        _store.Unpublish("blog");
        _proxy.DeleteLimit = 60;
        await Run(TimeSpan.FromSeconds(5));
        Assert.Equal(1, _proxy.Count("DELETE"));
        _proxy.DeleteLimit = null;
        await Run(TimeSpan.FromSeconds(70));
        Assert.Equal(2, _proxy.Count("DELETE"));
    }

    [Fact]
    public async Task An_oversized_list_does_not_block_asks_and_does_not_show_as_unreachable()
    {
        _proxy.OversizedList = true;
        _store.Ask("blog");
        await Run(TimeSpan.FromSeconds(60));                                         // the list is asked again and again, and cannot be read
        Assert.True(_proxy.Requests.Count(r => r.Method == "GET") >= 2);
        _store.Ask("shop");
        await Run(TimeSpan.FromSeconds(6));
        Assert.True(_proxy.Routes.ContainsKey("shop.example.com"));                  // the ask went out at once, no backoff in the way
        Assert.Null(_status.Read(_clock.GetUtcNow()).Trouble);
    }

    [Fact]
    public async Task Hosts_the_proxy_lists_that_are_not_ours_are_not_touched()
    {
        _proxy.Foreign.Add("other.example.com");
        _store.Ask("blog");
        await Run(TimeSpan.FromMinutes(5), advanceProxyEvery: TimeSpan.FromSeconds(20));
        Assert.DoesNotContain(_proxy.Requests, r => r.Path.EndsWith("other.example.com"));
        Assert.Equal(0, _proxy.Count("DELETE"));
    }

    [Fact]
    public async Task A_bad_request_marks_the_site_refused_without_a_retry()
    {
        _proxy.Script(_ => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"state\":\"refused\",\"reason\":\"invalid_host\"}") });
        var blog = _store.Ask("blog");
        await Run(TimeSpan.FromMinutes(10));
        Assert.Equal(("refused", "invalid_host"), (blog.State, blog.Note));
        Assert.Equal(1, _proxy.Count("PUT"));
    }

    [Fact]
    public async Task A_backlog_is_paced_at_eight_changes_and_twenty_requests_a_minute()
    {
        for (var i = 0; i < 30; i++) _store.Ask("site" + i);
        _proxy.Max = 100;
        await Run(TimeSpan.FromSeconds(59));
        Assert.Equal(8, _proxy.Count("PUT"));                                        // the first minute holds eight changes, not thirty
        Assert.True(_proxy.Requests.Count <= 20);
        await Run(TimeSpan.FromSeconds(60));
        Assert.InRange(_proxy.Count("PUT"), 16, 17);                                 // the next minute brings the next eight
        Assert.Contains(_store.Sites, s => s.Since is null);                         // the rest waits in the database, not lost
    }

    [Fact]
    public void The_budget_never_lets_more_than_the_limit_into_any_minute()
    {
        var budget = new RequestBudget();
        var t0 = new DateTimeOffset(2026, 11, 27, 0, 0, 0, TimeSpan.Zero);
        var now = t0;
        var changes = new List<DateTimeOffset>();
        var all = new List<DateTimeOffset>();
        for (var i = 0; i < 200; i++)
        {
            var isChange = i % 3 != 0;
            var wait = budget.WaitFor(isChange, now);
            now += wait;
            budget.Record(isChange, now);
            all.Add(now);
            if (isChange) changes.Add(now);
        }
        static int Worst(List<DateTimeOffset> times) => times.Max(t => times.Count(x => x >= t && x < t + TimeSpan.FromMinutes(1)));
        Assert.True(Worst(all) <= 20);
        Assert.True(Worst(changes) <= 8);
        Assert.True(now - t0 > TimeSpan.FromMinutes(8));                              // 200 calls could not have been sent in a burst
    }

    [Fact]
    public void The_poll_schedule_is_five_seconds_then_thirty_then_two_minutes_then_stops_after_an_hour()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), RouteTimes.PollEvery(TimeSpan.FromSeconds(59)));
        Assert.Equal(TimeSpan.FromSeconds(30), RouteTimes.PollEvery(TimeSpan.FromMinutes(1)));
        Assert.Equal(TimeSpan.FromSeconds(30), RouteTimes.PollEvery(TimeSpan.FromMinutes(10)));
        Assert.Equal(TimeSpan.FromMinutes(2), RouteTimes.PollEvery(TimeSpan.FromMinutes(11)));
        Assert.Equal(TimeSpan.FromMinutes(2), RouteTimes.PollEvery(TimeSpan.FromMinutes(70)));
        Assert.Null(RouteTimes.PollEvery(TimeSpan.FromMinutes(71)));
    }

    [Fact]
    public async Task Idle_means_one_look_at_start_and_then_one_every_ten_minutes_and_a_check_looks_at_once()
    {
        var blog = _store.Ask("blog");
        await Run(TimeSpan.FromMinutes(3), advanceProxyEvery: TimeSpan.FromSeconds(20));
        Assert.Equal("active", blog.State);
        var before = _proxy.Count("GET");
        await Run(TimeSpan.FromMinutes(31));
        Assert.InRange(_proxy.Count("GET") - before, 3, 4);
        before = _proxy.Count("GET");
        _signal.RequestPoll();
        await Run(TimeSpan.FromSeconds(5));
        Assert.Equal(before + 1, _proxy.Count("GET"));
    }
}
