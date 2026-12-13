using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>The files of a site; the site must be the person's own (DATA-03).</summary>
[NoTool("a page's own service; the tool door for sites is not built")]
public sealed class ReadSiteFiles(SiteStore store, SiteFileStore files) : Service<Guid, IReadOnlyList<SiteFile>>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesRead);

    protected override async ValueTask<Result<IReadOnlyList<SiteFile>>> Run(Call<Guid> c) =>
        await store.FindAsync(c.UserId, c.In, c.Ct) is null ? Error.NotFound() : await files.ListAsync(c.UserId, c.In, c.Ct);
}
