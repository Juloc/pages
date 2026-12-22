using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>Changes the switches (external, fallback index) of a site: the settings form of the site page.</summary>
[NoTool("the form of the site page: it changes a dangerous switch together with a routine one; a model uses set_site_external")]
public sealed class UpdateSite(SiteStore store, AuditStore audit) : Service<SiteUpdate, Site>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesWrite);

    protected override async ValueTask<Result<Site>> Run(Call<SiteUpdate> c)
    {
        var changed = await store.UpdateAsync(c.UserId, c.In.Id, null, c.In.External, c.In.FallbackIndex, c.Ct);
        if (!changed.Ok) return changed;
        c.Wrote();
        await audit.AddAsync(c.Caller.Name, "site.update", c.Client.Address, $"{changed.Value.Name}: external={changed.Value.External}; fallback={changed.Value.FallbackIndex}", c.Ct);
        return changed;
    }
}
