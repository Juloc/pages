using System.Text.Json.Nodes;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>Lets a site load from other servers, or stops it (its content policy). Dangerous: it loosens the protection of the site's readers, so it always asks.</summary>
[Tool]
public sealed class SetSiteExternal(SiteStore store, AuditStore audit) : Service<ExternalSwitch, Site>
{
    public override ServiceInfo Info => new(Op.Write, PagesHost.Perm.SitesWrite) { Danger = Danger.Dangerous, GoesOut = true };

    protected override async ValueTask<Result<Site>> Run(Call<ExternalSwitch> c)
    {
        if (await store.FindAsync(c.UserId, c.In.Id, c.Ct) is not { } before) return Error.NotFound();
        var changed = await store.UpdateAsync(c.UserId, c.In.Id, null, c.In.External, null, c.Ct);
        if (!changed.Ok) return changed;
        await audit.AddAsync(c.Caller.Name, "site.update", c.Client.Address, $"{changed.Value.Name}: external={changed.Value.External}; fallback={changed.Value.FallbackIndex}", c.Ct);
        if (c.Recording) c.Changed("update", "site", c.In.Id.ToString("D"), new JsonObject { ["external"] = before.External }, new JsonObject { ["external"] = c.In.External });
        return changed;
    }
}
