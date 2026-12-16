using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>Changes the name and/or the switches (external, fallback index) of a site; a rename moves its route at the proxy (see <see cref="SiteStore.UpdateAsync"/>).</summary>
[NoTool("a page's own step: it stays a button of the page, a model has the three site tools only")]
public sealed class UpdateSite(SiteStore store, PagesSettingsStore settings, AuditStore audit) : Service<SiteUpdate, Site>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesWrite);

    protected override async ValueTask<Result<Site>> Run(Call<SiteUpdate> c)
    {
        string? name = null;
        if (c.In.Name is not null)
        {
            var (checkedName, code) = await settings.CheckNameAsync(c.In.Name, c.Ct);
            if (checkedName is null) return PagesSettingsStore.NameError(code!);
            name = checkedName;
        }
        var before = await store.FindAsync(c.UserId, c.In.Id, c.Ct);
        var changed = await store.UpdateAsync(c.UserId, c.In.Id, name, c.In.External, c.In.FallbackIndex, c.Ct);
        if (!changed.Ok) return changed;
        c.Wrote();
        if (before is not null && name is not null && name != before.Name)
            await audit.AddAsync(c.Caller.Name, "site.rename", c.Client.Address, $"{before.Name} -> {name}", c.Ct);
        if (c.In.External is not null || c.In.FallbackIndex is not null)
            await audit.AddAsync(c.Caller.Name, "site.update", c.Client.Address, $"{changed.Value.Name}: external={changed.Value.External}; fallback={changed.Value.FallbackIndex}", c.Ct);
        return changed;
    }
}
