using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>Deletes a site with its files. A step-up (AUTH-15): a deleted site cannot be brought back. The audit names the site.</summary>
[NoTool("has a step-up")]
public sealed class DeleteSite(SiteStore store, AuditStore audit) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesWrite) { StepUp = "sites.delete" };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var site = await store.FindAsync(c.UserId, c.In, c.Ct);
        if (site is null || !await store.DeleteAsync(c.UserId, c.In, c.Ct)) return Error.NotFound();
        c.Wrote();
        await audit.AddAsync(c.Caller.Name, "site.delete", c.Client.Address, site.Name, c.Ct);
        return new None();
    }
}
