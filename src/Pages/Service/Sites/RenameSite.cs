using System.Text.Json.Nodes;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>
/// Renames a site; a rename moves its route at the proxy (see <see cref="SiteStore.UpdateAsync"/>), the files stay. Routine. It is no change of files, so <c>undo_site_change</c> does not take it back: the answer holds the name before, and renaming back to it does.
/// </summary>
[Tool]
public sealed class RenameSite(SiteStore store, PagesSettingsStore settings, AuditStore audit) : Service<RenameRequest, RenamedSite>
{
    public override ServiceInfo Info => new(Op.Write, PagesHost.Perm.SitesWrite) { GoesOut = true };

    protected override async ValueTask<Result<RenamedSite>> Run(Call<RenameRequest> c)
    {
        if (await store.FindAsync(c.UserId, c.In.Id, c.Ct) is not { } before) return Error.NotFound();
        var (name, code) = await settings.CheckNameAsync(c.In.Name, c.Ct);
        if (name is null) return PagesSettingsStore.NameError(code!);
        var changed = await store.UpdateAsync(c.UserId, c.In.Id, name, null, null, c.Ct);
        if (!changed.Ok) return changed.Error!;
        if (name != before.Name)
        {
            await audit.AddAsync(c.Caller.Name, "site.rename", c.Client.Address, $"{before.Name} -> {name}", c.Ct);
            if (c.Recording) c.Changed("update", "site", c.In.Id.ToString("D"), new JsonObject { ["name"] = before.Name }, new JsonObject { ["name"] = name });
        }
        return new RenamedSite(c.In.Id, name, before.Name, changed.Value.State, changed.Value.RouteState);
    }
}
