using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>One site of the person, or not found: what a page needs (the tool <c>read_site</c> also carries the route, which costs more trips).</summary>
[NoTool("a page's own step: read_site answers the same with the route")]
public sealed class ReadSiteRow : Service<Guid, Site>
{
    public override ServiceInfo Info => new(Op.Read, PagesHost.Perm.SitesRead);

    protected override async ValueTask<Result<Site>> Run(Call<Guid> c)
    {
        var rows = await c.Sql.QueryAsync(SiteStore.FindSql, SiteStore.ReadFound, c.Ct, c.UserId, c.In);
        return rows.Count == 1 ? rows[0] : Error.NotFound();
    }
}
