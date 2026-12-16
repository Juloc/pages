using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>"Ask again": the owner's button after a refusal (the job never does it by itself), or the first ask of a site published while the client was off.</summary>
[NoTool("a page's own step: it stays a button of the page, a model has the three site tools only")]
public sealed class AskRoute(SiteStore store, RouteStore routes, ProxySettingsStore proxy, RouteSignal signal, AuditStore audit, RouteViews views) : Service<Guid, RouteInfo>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesWrite);

    protected override async ValueTask<Result<RouteInfo>> Run(Call<Guid> c)
    {
        if (await store.FindAsync(c.UserId, c.In, c.Ct) is not { } site) return Error.NotFound();
        if (!(await proxy.GetAsync(c.Ct)).Active) return Error.Conflict("proxy.not_configured", "The proxy is not set up.");
        if (site.State != "published") return Error.Conflict("site.not_published", "The site is not published.");
        await routes.AskAsync(c.UserId, c.In, RouteHosts.Of(site.Name, await routes.DomainAsync(c.Ct)), c.Ct);
        c.Wrote();
        signal.Wake();
        await audit.AddAsync(c.Caller.Name, "site.route.ask", c.Client.Address, site.Name, c.Ct);
        return await views.OfAsync(c.UserId, c.In, c.Ct);
    }
}
