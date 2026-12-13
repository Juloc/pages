using Pages.Serving;

namespace Pages.Proxy;

public enum WorkKind { Put, DeleteSite, DeleteRemoval }

/// <summary>One change that is due: ask for the host of a site, delete the host of a taken-back site, or delete a host that no site holds any more.</summary>
public sealed record RouteWork(WorkKind Kind, string Host, Guid? SiteId, string? Name = null);

/// <summary>A site that has something to do with the proxy: <c>Want</c> is none, present or absent; <c>Since</c> is null until the proxy has answered an ask.</summary>
public sealed record TrackedSite(Guid Id, string Name, string Want, string State, DateTimeOffset? Since)
{
    /// <summary>The proxy is not done yet: the route is asked or has no certificate yet, or the removal is not live.</summary>
    public bool Pending => State == "removing" || (Want == "present" && Since is not null && State is "asked" or "cert_pending");
}

/// <summary>What the engine needs from the database. The real one is <see cref="RouteStore"/>; the tests use one in memory.</summary>
public interface IRouteStore
{
    Task<string?> DomainAsync(CancellationToken ct);
    /// <summary>The next change that is due (a delete only when <paramref name="deletes"/> is true), or null. A site whose host can never be asked for is cleaned up here.</summary>
    Task<RouteWork?> NextChangeAsync(DateTimeOffset now, bool deletes, CancellationToken ct);
    Task<IReadOnlyList<TrackedSite>> TrackedAsync(CancellationToken ct);
    /// <summary>The proxy's answer for a site that wants its route: state, reason, since, certificate. Ignored when the site wants nothing (it was taken back meanwhile).</summary>
    /// <summary><paramref name="name"/> is the site's name the call was made for: an answer for a name the site no longer has (renamed meanwhile) is dropped.</summary>
    Task SetAnswerAsync(Guid siteId, string name, ProxyRoute route, DateTimeOffset now, CancellationToken ct);
    Task SetRefusedAsync(Guid siteId, string name, string reason, DateTimeOffset now, CancellationToken ct);
    /// <summary>The proxy took the delete: the route is being removed.</summary>
    Task SetRemovingAsync(Guid siteId, DateTimeOffset now, CancellationToken ct);
    /// <summary>The route is gone at the proxy: the site is back to "no route".</summary>
    Task FinishRemovalAsync(Guid siteId, CancellationToken ct);
    Task RemovalDoneAsync(string host, CancellationToken ct);
    Task RemovalLaterAsync(string host, DateTimeOffset at, CancellationToken ct);
    /// <summary>What waits for a delete: whether a taken-back site holds one, and the earliest <c>retry_after</c> after <paramref name="now"/> of a queued removal (null: none).</summary>
    Task<HeldDeletes> HeldDeletesAsync(DateTimeOffset now, CancellationToken ct);
}

public readonly record struct HeldDeletes(bool SiteDelete, DateTimeOffset? RemovalRetryAt);

/// <summary>
/// Brings what the owner wants (<c>route_want</c>) and what the proxy has together, one call at a time, idempotently: nothing is queued in memory, so a restart or a
/// pause loses nothing. <see cref="StepAsync"/> does at most one request and says how long to wait before the next step. The proxy's contract: see
/// docs/ARCHITECTURE.md ("Proxy app"). It never asks again after a refusal (the owner has the button), it never lets a failure of the proxy change a site's state
/// except through the proxy's own answer, and publishing never depends on it.
/// </summary>
public sealed class RouteEngine(IRouteStore store, IProxyClient client, IProxyConfigSource config, ProxyStatus status, RouteSignal signal, TimeProvider clock)
{
    private readonly RequestBudget _budget = new();
    private DateTimeOffset _blockedUntil, _deleteBlockedUntil;
    private DateTimeOffset? _waitingSince, _lastPoll;
    private int _failures;
    private bool _force;

    public async Task<TimeSpan> StepAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (signal.TakeConfigChanged()) { status.Reset(); _blockedUntil = _deleteBlockedUntil = default; _failures = 0; _lastPoll = null; }
        var cfg = await config.GetAsync(ct);
        if (!cfg.Active) { status.Reset(); return RouteTimes.Idle; }
        if (status.KeyRefused) return RouteTimes.Idle;                      // until the settings change: a wrong key is not tried again and again
        if (_blockedUntil > now) return _blockedUntil - now;

        if (await store.NextChangeAsync(now, now >= _deleteBlockedUntil, ct) is { } work)
        {
            var wait = _budget.WaitFor(true, now);
            if (wait > TimeSpan.Zero) return wait;
            _budget.Record(true, now);
            return await ChangeAsync(work, now, ct);
        }
        return await WakeForDeletesAsync(await PollAsync(now, ct), now, ct);
    }

    /// <summary>A held delete (the daily limit) must not wait for the slow poll: the step comes back when the delete may go on.</summary>
    private async Task<TimeSpan> WakeForDeletesAsync(TimeSpan wait, DateTimeOffset now, CancellationToken ct)
    {
        if (wait <= TimeSpan.Zero) return wait;
        var held = await store.HeldDeletesAsync(now, ct);
        DateTimeOffset? at = held.RemovalRetryAt;
        if (held.SiteDelete && _deleteBlockedUntil > now && (at is null || _deleteBlockedUntil < at)) at = _deleteBlockedUntil;
        return at is { } when && when - now is var d && d < wait ? (d > TimeSpan.Zero ? d : TimeSpan.Zero) : wait;
    }

    private async Task<TimeSpan> ChangeAsync(RouteWork work, DateTimeOffset now, CancellationToken ct)
    {
        var delete = work.Kind != WorkKind.Put;
        var reply = delete ? await client.DeleteAsync(work.Host, ct) : await client.PutAsync(work.Host, ct);
        if (!reply.Ok)
        {
            if (reply.Outcome == ProxyOutcome.Invalid)
            {
                // a bug of ours or a host the proxy will never take: no retry. An ask is marked refused; a delete is dropped (nothing can be held under that name)
                if (work.Kind == WorkKind.Put) await store.SetRefusedAsync(work.SiteId!.Value, work.Name!, reply.Reason is { Length: > 0 } r && r != "not_configured" ? r : "invalid_host", now, ct);
                else if (work.Kind == WorkKind.DeleteRemoval) await store.RemovalDoneAsync(work.Host, ct);
                else await store.FinishRemovalAsync(work.SiteId!.Value, ct);
                return TimeSpan.Zero;
            }
            if (reply.Outcome == ProxyOutcome.RateLimited && delete)
            {
                // the daily limit: the removal stays queued, only deletes wait; asking and looking go on
                var until = now + RouteTimes.Later(reply.RetryAfter, true);
                _deleteBlockedUntil = until;
                if (work.Kind == WorkKind.DeleteRemoval) await store.RemovalLaterAsync(work.Host, until, ct);
                status.Busy(until);
                return TimeSpan.Zero;
            }
            return Trouble(reply.Outcome, reply.RetryAfter, now);
        }

        Good(now);
        _waitingSince = now;                                                    // something new waits: look often again
        switch (work.Kind)
        {
            case WorkKind.Put:
                if (reply.Value is { } route) await store.SetAnswerAsync(work.SiteId!.Value, work.Name!, route, now, ct);
                break;
            case WorkKind.DeleteRemoval:
                await store.RemovalDoneAsync(work.Host, ct);
                break;
            default:
                if (reply.Value is null) await store.FinishRemovalAsync(work.SiteId!.Value, ct);      // 204: it was gone already
                else await store.SetRemovingAsync(work.SiteId!.Value, now, ct);                     // 202: poll until it is gone
                break;
        }
        return TimeSpan.Zero;
    }

    private async Task<TimeSpan> PollAsync(DateTimeOffset now, CancellationToken ct)
    {
        var tracked = await store.TrackedAsync(ct);
        if (tracked.Count == 0) { _waitingSince = null; status.PollStopped(false); return RouteTimes.Idle; }
        if (signal.TakePoll()) _force = true;
        TimeSpan every;
        if (tracked.Any(t => t.Pending))
        {
            _waitingSince ??= now;
            var active = RouteTimes.PollEvery(now - _waitingSince.Value);
            status.PollStopped(active is null);
            every = active ?? RouteTimes.Idle;
        }
        else { _waitingSince = null; status.PollStopped(false); every = RouteTimes.Idle; }
        var due = _lastPoll is { } last ? last + every - now : TimeSpan.Zero;
        if (!_force && due > TimeSpan.Zero) return due;

        var wait = _budget.WaitFor(false, now);
        if (wait > TimeSpan.Zero) return wait;
        _budget.Record(false, now);
        var reply = await client.ListAsync(ct);
        if (reply.Outcome == ProxyOutcome.TooLarge)
        {
            // the proxy is up and answers, only the list is more than we read: look again at the usual pace, but asks and deletes go on (no block)
            Good(now);
            _lastPoll = now;
            _force = false;
            return TimeSpan.Zero;
        }
        if (!reply.Ok) return Trouble(reply.Outcome, reply.RetryAfter, now);
        Good(now);
        _lastPoll = now;
        _force = false;
        await ApplyAsync(tracked, reply.Value!, now, ct);
        return TimeSpan.Zero;
    }

    /// <summary>What the list says, for every site that has an ask or a removal. Hosts the list holds that no site of ours has are not touched.</summary>
    private async Task ApplyAsync(IReadOnlyList<TrackedSite> tracked, IReadOnlyList<ProxyRoute> routes, DateTimeOffset now, CancellationToken ct)
    {
        var byHost = new Dictionary<string, ProxyRoute>(StringComparer.Ordinal);
        foreach (var r in routes) byHost[r.Host] = r;
        var domain = await store.DomainAsync(ct);
        foreach (var site in tracked)
        {
            if (RouteHosts.Of(site.Name, domain) is not { } host) continue;
            byHost.TryGetValue(host, out var route);
            if (site.Want == "absent")
            {
                if (route is null) await store.FinishRemovalAsync(site.Id, ct);
            }
            else if (site.Since is not null)
            {
                // gone from the list although it was asked: the owner removed it at the proxy. Never asked again by itself. (A refusal the proxy
                // gave stays as it is: the list need not hold refused hosts, and the reason the proxy gave is the better one.)
                if (route is null) { if (site.State != "refused") await store.SetRefusedAsync(site.Id, site.Name, "removed_by_owner", now, ct); }
                else await store.SetAnswerAsync(site.Id, site.Name, route, now, ct);
            }
        }
    }

    private void Good(DateTimeOffset now) { _failures = 0; status.Good(now); }

    private TimeSpan Trouble(ProxyOutcome outcome, TimeSpan retryAfter, DateTimeOffset now)
    {
        switch (outcome)
        {
            case ProxyOutcome.Unauthorized:
                status.RefuseKey();
                return RouteTimes.Idle;
            case ProxyOutcome.RateLimited:
                var later = RouteTimes.Later(retryAfter, false);
                _blockedUntil = now + later;
                status.Busy(_blockedUntil);
                return later;
            default:
                var backoff = RouteTimes.Backoff(++_failures);
                _blockedUntil = now + backoff;
                status.Unreachable(now);
                return backoff;
        }
    }
}

public static class RouteHosts
{
    /// <summary>The host of a site: <c>name.domain</c>. Null without a domain, and when the domain has a port (the machine's own tests): such a host is never asked for.</summary>
    public static string? Of(string name, string? domain)
    {
        if (string.IsNullOrEmpty(domain) || domain.Contains(':')) return null;
        var host = name + "." + domain;
        return HttpProxyClient.IsAskable(host) ? host : null;
    }
}
