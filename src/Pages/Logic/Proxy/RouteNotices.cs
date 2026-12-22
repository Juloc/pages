using System.Net;
using System.Text;
using Base.Accounts;
using Base.Data;
using Base.Ui;
using Base.Web.Notifications;
using Npgsql;

namespace Pages.Proxy;

/// <summary>
/// What Pages tells the owner of a site through the base's notifications (SHELL-05): that the address was refused, and that a certificate has been pending for <see cref="RouteTimes.CertPatience"/>. Each once per event:
/// a refusal when the stored state turns (<see cref="RouteStore.Refused"/>), a wait for a certificate by the mark <c>route_cert_told</c>. Called by the route job after the writes are committed. Only the owner is told.
/// </summary>
public sealed class RouteNotices(NpgsqlDataSource db, RouteStore routes, Notifier notifier, TextCatalog texts, TimeProvider time, ILogger<RouteNotices> log)
{
    public const string RefusedKind = "site.address.refused", CertKind = "site.certificate";

    // a taken-back or deleted site, and a proxy app that is off, never tell anything
    private const string Waiting = "route_state = 'cert_pending' and route_want = 'present' and state = 'published' and deleted_at is null and not route_cert_told and " + ProxySettingsStore.ActiveSql;

    private sealed record Due(Guid Person, Guid Site, string Name);

    /// <summary>Sends what is due and says when the next wait for a certificate becomes due (<see cref="TimeSpan.MaxValue"/>: none waits).</summary>
    public async Task<TimeSpan> SendAsync(CancellationToken ct)
    {
        while (routes.Refused.TryDequeue(out var refused))
        {
            try
            {
                await TellAsync(refused.Person, refused.SiteId, RefusedKind, "sites.notice.refused.title", Sites.RouteWords.ReasonKey(refused.Reason), refused.Name, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning("A notice of a refused address could not be sent ({Kind})", e.GetType().Name); }
        }

        var now = time.GetUtcNow();
        var due = await db.QueryAsync("update sites set route_cert_told = true where " + Waiting + " and route_cert_since <= $1 returning user_id, id, name",
            r => new Due(r.GetGuid(0), r.GetGuid(1), r.GetString(2)), ct, now - RouteTimes.CertPatience);
        var failed = false;
        foreach (var site in due)
        {
            try { await TellAsync(site.Person, site.Site, CertKind, "sites.notice.cert.title", "sites.notice.cert.body", site.Name, ct); }
            catch (Exception e)
            {
                // nobody was told: the mark is taken back, so a later round tells it
                await db.ExecAsync("update sites set route_cert_told = false where id = $1", CancellationToken.None, site.Site);
                if (e is OperationCanceledException) throw;
                failed = true;
                log.LogWarning("A notice of a missing certificate could not be sent ({Kind})", e.GetType().Name);
            }
        }
        if (failed) return TimeSpan.FromMinutes(1);
        var next = await db.QueryAsync("select min(route_cert_since) from sites where " + Waiting, r => r.IsDBNull(0) ? (DateTimeOffset?)null : r.Time(0), ct);
        if (next[0] is not { } since) return TimeSpan.MaxValue;
        var wait = since + RouteTimes.CertPatience - now;
        return wait > TimeSpan.FromSeconds(1) ? wait : TimeSpan.FromSeconds(1);
    }

    /// <summary>The notice in the language of the owner; its link leads to the tab "Adresse" of the site.</summary>
    private async Task TellAsync(Guid person, Guid site, string kind, string titleKey, string bodyKey, string name, CancellationToken ct)
    {
        var chosen = await db.ScalarAsync<string>("select value #>> '{}' from user_settings where user_id = $1 and key = 'lang'", ct, person);
        var set = texts.For(texts.Offers(chosen) ? chosen : texts.Fallback);
        string Plain(string key) => WebUtility.HtmlDecode(Encoding.UTF8.GetString(set.Get(key)));
        await notifier.SendAsync(person, new NotificationDraft(kind, Plain(titleKey).Replace("{name}", name, StringComparison.Ordinal), Plain(bodyKey),
            "/sites/" + site.ToString("D") + "/address", "warn", "site:" + site.ToString("N")), ct);
    }
}
