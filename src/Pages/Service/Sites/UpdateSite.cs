using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>Changes the name and/or the switches (external, fallback index) of a site; a rename moves its route at the proxy (see <see cref="SiteStore.UpdateAsync"/>).</summary>
[NoTool("a page's own service; the tool door for sites is not built")]
public sealed class UpdateSite(SiteStore store, PagesSettingsStore settings) : Service<SiteUpdate, Site>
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
        var changed = await store.UpdateAsync(c.UserId, c.In.Id, name, c.In.External, c.In.FallbackIndex, c.Ct);
        if (changed.Ok) c.Wrote();
        return changed;
    }
}
