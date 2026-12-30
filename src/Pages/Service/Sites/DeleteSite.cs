using System.Text.Json.Nodes;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>
/// Deletes a site: it is off the net at once and lies in the bin for 30 days (<see cref="SiteStore.ArchiveAsync"/>), with its files and states; <see cref="RestoreSite"/> takes it back, after that it is deleted for good. No step-up
/// (owner, 15 Dec: no "confirm it is you"; the page asks its short question). Dangerous: a tool call always asks. The audit names the site.
/// </summary>
[Tool]
public sealed class DeleteSite(SiteStore store, AuditStore audit, TimeProvider time) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, PagesHost.Perm.SitesWrite) { Danger = Danger.Dangerous, Restore = typeof(RestoreSite), GoesOut = false };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        if (await store.ArchiveAsync(c.Tx, c.UserId, c.In, time.GetUtcNow(), c.Ct) is not { } name) return Error.NotFound();
        c.Archive("site", c.In.ToString("D"), new JsonObject { ["id"] = c.In.ToString("D"), ["name"] = name });
        await audit.AddAsync(c.Caller.Name, "site.delete", c.Client.Address, name, c.Ct);
        return new None();
    }
}
