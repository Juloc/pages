using System.Collections.Concurrent;
using System.Text.Json;
using Base.Data;
using Base.Web.Settings;
using Npgsql;
using Pages.Serving;

namespace Pages.Proxy;

/// <summary>What the page shows of a site's route (the proxy's last answer).</summary>
public sealed record RouteRow(string State, string Want, string? Reason, DateTimeOffset? Since, DateTimeOffset? CheckedAt, DateTimeOffset? CertUntil);

public sealed record SiteRef(Guid Id, string Name);

/// <summary>A route that has just turned into "refused" for a cause that is not the owner's own act: the owner is to be told.</summary>
public sealed record RefusedRoute(Guid Person, Guid SiteId, string Name, string Reason);

/// <summary>The route columns of the sites in the database. Every statement that changes a site's route names the site; the reconciler's own statements never touch anything else.</summary>
public sealed class RouteStore(NpgsqlDataSource db, SettingsStore settings) : IRouteStore
{
    private long _changes;

    /// <summary>How many times the route job wrote a state of a route (the job tells the live regions of the pages when this moved).</summary>
    public long Changes => Interlocked.Read(ref _changes);

    /// <summary>The routes that turned "refused" since <see cref="RouteNotices"/> last looked. The turn is read from the stored state, so it happens once, also across restarts.</summary>
    public ConcurrentQueue<RefusedRoute> Refused { get; } = new();

    private async Task Mark(Task write) { await write; Interlocked.Increment(ref _changes); }

    private sealed record Before(string State, Guid Person);

    /// <summary>
    /// Writes the state of a route with <paramref name="sql"/>, which returns the state before and the owner, and queues the notice when the state turns "refused". "removed_by_owner" is the person's own act at the proxy.
    /// </summary>
    private async Task Write(Guid siteId, string name, string state, string? reason, string sql, CancellationToken ct, params object?[] args)
    {
        var before = await db.FirstAsync(sql, r => new Before(r.GetString(0), r.GetGuid(1)), ct, args);
        Interlocked.Increment(ref _changes);
        if (before is not null && state == "refused" && before.State != "refused" && reason != "removed_by_owner")
            Refused.Enqueue(new(before.Person, siteId, name, reason ?? ""));
    }

    // the row is locked and read first, so the answer says what the state was before this write
    private static string Was(int name) => $"with old as (select id, route_state as was from sites where id = $1 and name = ${name} and route_want = 'present' for update) ";

    public async Task<string?> DomainAsync(CancellationToken ct)
    {
        var all = await settings.GetInstanceAsync(ct);
        return all.TryGetValue(SitesSettings.Domain, out var json) && JsonSerializer.Deserialize<string>(json) is { Length: > 0 } d ? d.Trim().ToLowerInvariant() : null;       // with the port, if there is one: such a host is never asked for
    }

    public async Task<RouteWork?> NextChangeAsync(DateTimeOffset now, bool deletes, CancellationToken ct)
    {
        var domain = await DomainAsync(ct);
        if (deletes)
        {
            if (await db.ScalarAsync<string>("select host from route_removals where retry_after is null or retry_after <= $1 order by since limit 1", ct, now) is { } host)
                return new RouteWork(WorkKind.DeleteRemoval, host, null);
            // a site whose host can never be asked for is let go; the next one is looked at
            while (await db.FirstAsync("select id, name from sites where route_want = 'absent' and route_state <> 'removing' order by updated_at limit 1", r => new SiteRef(r.GetGuid(0), r.GetString(1)), ct) is { } gone)
            {
                if (RouteHosts.Of(gone.Name, domain) is { } h) return new RouteWork(WorkKind.DeleteSite, h, gone.Id);
                await FinishRemovalAsync(gone.Id, ct);
            }
        }
        while (await db.FirstAsync("select id, name from sites where route_want = 'present' and route_since is null order by updated_at limit 1", r => new SiteRef(r.GetGuid(0), r.GetString(1)), ct) is { } ask)
        {
            if (RouteHosts.Of(ask.Name, domain) is { } h) return new RouteWork(WorkKind.Put, h, ask.Id, ask.Name);
            await db.ExecAsync("update sites set route_want = 'none', route_state = 'none' where id = $1", ct, ask.Id);
        }
        return null;
    }

    public async Task<IReadOnlyList<TrackedSite>> TrackedAsync(CancellationToken ct) =>
        await db.QueryAsync("select id, name, route_want, route_state, route_since from sites where route_want <> 'none' or route_state = 'removing'",
            r => new TrackedSite(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.Time(4)), ct);

    public Task SetAnswerAsync(Guid siteId, string name, ProxyRoute route, DateTimeOffset now, CancellationToken ct)
    {
        var state = KnownState(route.State);
        return Write(siteId, name, state, route.Reason,
            Was(7) + "update sites set route_state = $2, route_note = $3, route_since = $4, route_checked_at = $5, route_cert_until = $6, " +
            // the wait for the certificate starts when the route turns into cert_pending and goes on while it stays so
            "route_cert_since = case when $2 <> 'cert_pending' then null when old.was = 'cert_pending' then coalesce(route_cert_since, $5) else $5 end, " +
            "route_cert_told = $2 = 'cert_pending' and old.was = 'cert_pending' and route_cert_told from old where sites.id = old.id returning old.was, sites.user_id",
            ct, siteId, state, route.Reason, route.Since ?? now, now, route.Certificate is { State: "valid" } c ? c.NotAfter : null, name);
    }

    public Task SetRefusedAsync(Guid siteId, string name, string reason, DateTimeOffset now, CancellationToken ct) =>
        Write(siteId, name, "refused", reason,
            Was(4) + "update sites set route_state = 'refused', route_note = $2, route_since = $3, route_checked_at = $3, route_cert_until = null from old where sites.id = old.id returning old.was, sites.user_id",
            ct, siteId, reason, now, name);

    public Task SetRemovingAsync(Guid siteId, DateTimeOffset now, CancellationToken ct) =>
        Mark(db.ExecAsync("update sites set route_state = 'removing', route_note = null, route_checked_at = $2, route_cert_until = null where id = $1 and route_want = 'absent'", ct, siteId, now));

    public Task FinishRemovalAsync(Guid siteId, CancellationToken ct) =>
        Mark(db.ExecAsync("update sites set route_state = 'none', route_want = 'none', route_note = null, route_since = null, route_checked_at = null, route_cert_until = null where id = $1 and route_want <> 'present'", ct, siteId));

    public Task RemovalDoneAsync(string host, CancellationToken ct) => db.ExecAsync("delete from route_removals where host = $1", ct, host);
    public Task RemovalLaterAsync(string host, DateTimeOffset at, CancellationToken ct) => db.ExecAsync("update route_removals set retry_after = $2 where host = $1", ct, host, at);

    public async Task<HeldDeletes> HeldDeletesAsync(DateTimeOffset now, CancellationToken ct)
    {
        var site = await db.ScalarAsync<long>("select count(*) from sites where route_want = 'absent' and route_state <> 'removing'", ct) > 0;
        var at = await db.QueryAsync("select retry_after from route_removals where retry_after > $1 order by retry_after limit 1", r => r.Time(0), ct, now);
        return new HeldDeletes(site, at.Count > 0 ? at[0] : null);
    }

    // a state the proxy might add one day is shown as "asked" until this app knows it (the check constraint would refuse it)
    private static string KnownState(string s) => s is "asked" or "cert_pending" or "active" or "refused" or "removing" ? s : "asked";

    // ---- for the pages of the person ----

    public Task<RouteRow?> InfoAsync(Guid userId, Guid id, CancellationToken ct) =>
        db.FirstAsync("select route_state, route_want, route_note, route_since, route_checked_at, route_cert_until from sites where user_id = $1 and id = $2 and deleted_at is null",
            r => new RouteRow(r.GetString(0), r.GetString(1), r.TextOrNull(2), r.IsDBNull(3) ? null : r.Time(3), r.IsDBNull(4) ? null : r.Time(4), r.IsDBNull(5) ? null : r.Time(5)), ct, userId, id);

    /// <summary>"Ask again" (also the first ask for a site published while the client was off): only a published site whose route is not asked or live.</summary>
    public async Task<bool> AskAsync(Guid userId, Guid id, string? host, CancellationToken ct)
    {
        if (host is null) return false;
        return await db.InTransactionAsync(async (conn, tx) =>
        {
            var n = await conn.ExecAsync(tx, "update sites set route_want = 'present', route_state = 'asked', route_note = null, route_since = null, route_checked_at = null, route_cert_until = null " +
                "where user_id = $1 and id = $2 and state = 'published' and deleted_at is null and route_state in ('none', 'refused')", ct, userId, id);
            if (n == 1) await conn.ExecAsync(tx, "delete from route_removals where host = $1", ct, host);
            return n == 1;
        }, ct);
    }
}
