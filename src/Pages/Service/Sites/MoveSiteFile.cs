using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>Renames or moves a file or folder of a site.</summary>
[NoTool("a page's own step: it stays a button of the page, a model has the three site tools only")]
public sealed class MoveSiteFile(SiteStore store, SiteFileStore files) : Service<MoveRequest, None>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesWrite);

    protected override Error? Validate(MoveRequest input) => SitePaths.Normalize(input.From) is null || SitePaths.Normalize(input.To) is null ? ReadSiteFile.PathInvalid : null;

    protected override async ValueTask<Result<None>> Run(Call<MoveRequest> c)
    {
        var (from, to) = (SitePaths.Normalize(c.In.From)!, SitePaths.Normalize(c.In.To)!);
        if (await store.FindAsync(c.UserId, c.In.Id, c.Ct) is null) return Error.NotFound();
        var moved = await files.MoveAsync(c.UserId, c.In.Id, from, to, c.Ct);
        if (!moved.Ok) return moved.Error!;
        c.Wrote();
        return new None();
    }
}
