using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>The tool <c>read_site</c>: one site of the person with its address (the route: the host name, whether the proxy app makes it, and what it last said), and whether it has its own 404 page.</summary>
[Tool(Main = true)]
public sealed class ReadSite(SiteStore store, RouteViews views) : Service<Guid, SiteDetail>
{
    public override ServiceInfo Info => new(Op.Read, PagesHost.Perm.SitesRead);

    protected override async ValueTask<Result<SiteDetail>> Run(Call<Guid> c)
    {
        if (await store.FindAsync(c.UserId, c.In, c.Ct) is not { } site) return Error.NotFound();
        var route = await views.OfAsync(c.UserId, c.In, c.Ct);
        return route.Ok ? new SiteDetail(site, route.Value) : route.Error!;
    }
}
