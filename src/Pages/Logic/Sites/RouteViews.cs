using Base.Core;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>What the proxy last said about a site's route, or (without the client) what the person does by hand: the host name and where it has to point.</summary>
public sealed class RouteViews(SiteStore sites, PagesSettingsStore settings, RouteStore routes, ProxySettingsStore proxy, ProxyStatus status, TimeProvider clock)
{
    public async Task<Result<RouteInfo>> OfAsync(Guid userId, Guid id, CancellationToken ct)
    {
        if (await sites.FindAsync(userId, id, ct) is not { } site || await routes.InfoAsync(userId, id, ct) is not { } row) return Error.NotFound();
        var s0 = await settings.ReadAsync(ct);
        var active = (await proxy.GetAsync(ct)).Active;
        var s = status.Read(clock.GetUtcNow());
        return new RouteInfo(row.State, string.IsNullOrEmpty(s0.Domain) ? null : site.Name + "." + s0.Domain, SiteServer.Port, !string.IsNullOrEmpty(s0.PreviewHost), s0.SitesTarget is { Length: > 0 } t ? t : null,
            active, row.Want, row.Reason, row.Since, row.CheckedAt, row.CertUntil, active ? s.Trouble : null, s.BusyUntil, s.LastGood, active && s.PollStopped);
    }
}
