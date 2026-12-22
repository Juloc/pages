using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>The deleted sites of the person that can still be restored, with the days they are still kept. The statement names the owner (DATA-03).</summary>
[NoTool("what an AI deleted is on 'what my AI did', and an AI never restores for itself (TOOL-06)")]
public sealed class ReadDeletedSites(SiteStore store, TimeProvider time) : Service<None, IReadOnlyList<DeletedSite>>
{
    public override ServiceInfo Info => new(Op.Read, PagesHost.Perm.SitesWrite);

    protected override async ValueTask<Result<IReadOnlyList<DeletedSite>>> Run(Call<None> c)
    {
        var now = time.GetUtcNow();
        var rows = await store.ListDeletedAsync(c.UserId, now, c.Ct);
        return rows.Select(r => new DeletedSite(r.Id, r.Name, Math.Max(1, (int)Math.Ceiling((r.DeletedAt + Bin.Keep - now).TotalDays)))).ToList();
    }
}
