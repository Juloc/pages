using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>The saved states of one of the person's sites, newest first (the newest 200): when, by whom or which tool, and how many files each added, changed and removed. A site of somebody else answers like one that does not exist (DATA-03).</summary>
[Tool]
public sealed class ReadSiteVersions(SiteStore store, SiteVersionStore versions) : Service<Guid, IReadOnlyList<SiteState>>
{
    public override ServiceInfo Info => new(Op.Read, PagesHost.Perm.SitesRead);

    protected override async ValueTask<Result<IReadOnlyList<SiteState>>> Run(Call<Guid> c) =>
        await store.FindAsync(c.UserId, c.In, c.Ct) is null ? Error.NotFound() : await versions.ListAsync(c.UserId, c.In, 200, c.Ct);
}
