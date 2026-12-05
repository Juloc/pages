using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>The sites of the person (DATA-03: the statement names the owner). The statement is the one of the old store.</summary>
[NoTool("a page's own service; the tool door for sites is not built")]
public sealed class ReadSites : Service<None, IReadOnlyList<Site>>
{
    public override ServiceInfo Info => new(Op.Read, PagesHost.Perm.SitesRead);

    protected override async ValueTask<Result<IReadOnlyList<Site>>> Run(Call<None> c) =>
        await c.Sql.QueryAsync(SiteStore.ListSql, SiteStore.Read, c.Ct, c.UserId);
}
