using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>The route of a site: what the proxy last said, or (without the client) what the person does by hand.</summary>
[NoTool("a page's own service; the tool door for sites is not built")]
public sealed class ReadRoute(RouteViews views) : Service<Guid, RouteInfo>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesRead);

    protected override async ValueTask<Result<RouteInfo>> Run(Call<Guid> c) => await views.OfAsync(c.UserId, c.In, c.Ct);
}
