using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>One site of the person, or not found.</summary>
[NoTool("a page's own step: it stays a button of the page, a model has the three site tools only")]
public sealed class ReadSite : Service<Guid, Site>
{
    public override ServiceInfo Info => new(Op.Read, PagesHost.Perm.SitesRead);

    protected override async ValueTask<Result<Site>> Run(Call<Guid> c)
    {
        var rows = await c.Sql.QueryAsync(SiteStore.FindSql, SiteStore.Read, c.Ct, c.UserId, c.In);
        return rows.Count == 1 ? rows[0] : Error.NotFound();
    }
}
