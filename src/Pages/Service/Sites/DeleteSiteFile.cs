using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>Deletes one file or folder of a site.</summary>
[NoTool("a page's own step: it stays a button of the page, a model has the three site tools only")]
public sealed class DeleteSiteFile(SiteStore store, SiteFileStore files) : Service<SitePath, None>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesWrite) { Danger = Danger.Dangerous };

    protected override Error? Validate(SitePath input) => SitePaths.Normalize(input.Path) is null ? ReadSiteFile.PathInvalid : null;

    protected override async ValueTask<Result<None>> Run(Call<SitePath> c)
    {
        var clean = SitePaths.Normalize(c.In.Path)!;
        if (await store.FindAsync(c.UserId, c.In.Id, c.Ct) is null) return Error.NotFound();
        if (!await files.DeleteAsync(c.UserId, c.In.Id, clean, c.Ct)) return Error.NotFound();
        c.Wrote();
        return new None();
    }
}
