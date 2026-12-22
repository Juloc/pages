using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>The sites of the person, one bounded page by cursor (LIST-01), by name, with whether the proxy app is set up (the list tells "route missing" only then) and whether there are deleted sites that can still be restored. The cursor is the name of the last row; the statement names the owner (DATA-03).</summary>
[Tool(Main = true)]
public sealed class ReadSites(ProxySettingsStore proxy, TimeProvider time) : Service<SitesQuery, SitesView>
{
    public const int PageSize = 30;

    public override ServiceInfo Info => new(Op.Read, PagesHost.Perm.SitesRead);

    protected override async ValueTask<Result<SitesView>> Run(Call<SitesQuery> c)
    {
        var limit = Math.Clamp(c.In.Limit, 1, PageRequest.MaxLimit);
        string? after = Cursor.TryDecode(c.In.After, 1, out var parts) ? parts[0] : null;
        var rows = await c.Sql.QueryAsync(SiteStore.PageSql, SiteStore.Read, c.Ct, c.UserId, after, limit + 1);
        var page = Page<Site>.From(rows, limit, s => Cursor.Encode(s.Name));
        var deleted = (await c.Sql.QueryAsync(SiteStore.HasDeletedSql, r => r.GetBoolean(0), c.Ct, c.UserId, time.GetUtcNow() - Bin.Keep))[0];
        return new SitesView(page, (await proxy.GetAsync(c.Ct)).Active, deleted);
    }
}
