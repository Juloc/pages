using Base.Core;
using Base.Service;
using Pages.Proxy;

namespace Pages.Sites;

/// <summary>The numbers and the last changed sites of the caller for the widget "Seiten": one statement, which names the owner (DATA-03).</summary>
[NoTool("the numbers of the desk's widget; read_sites has them")]
public sealed class ReadSitesGlance(TimeProvider time) : Service<None, SitesGlance>
{
    public override ServiceInfo Info => new(Op.Read, PagesHost.Perm.SitesRead);

    protected override async ValueTask<Result<SitesGlance>> Run(Call<None> c)
    {
        var rows = await c.Sql.QueryAsync(SiteStore.GlanceSql, SiteStore.ReadGlance, c.Ct, c.UserId, time.GetUtcNow() - RouteTimes.CertPatience);
        return rows.Count == 0
            ? new SitesGlance(0, 0, false, [])
            : new SitesGlance(rows[0].Online, rows[0].Problems, rows[0].Automatic, [.. rows.Select(r => r.Site)]);
    }
}
