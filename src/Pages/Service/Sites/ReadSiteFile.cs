using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>
/// Opens one file of a site for a download. Whoever shows it must send it as a download, never as a page (<c>Content-Disposition: attachment</c>, <c>nosniff</c>, a neutral type):
/// a file of a site must not run on the origin of the app.
/// </summary>
[NoTool("a page's own step: it stays a button of the page, a model has the three site tools only")]
public sealed class ReadSiteFile(SiteStore store, SiteFileStore files) : Service<SitePath, SiteFileOpen>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesRead);

    protected override Error? Validate(SitePath input) => SitePaths.Normalize(input.Path) is null ? PathInvalid : null;

    internal static Error PathInvalid => Error.Invalid("path_invalid", "The path is not allowed.");

    protected override async ValueTask<Result<SiteFileOpen>> Run(Call<SitePath> c)
    {
        var clean = SitePaths.Normalize(c.In.Path)!;
        if (await store.FindAsync(c.UserId, c.In.Id, c.Ct) is null) return Error.NotFound();
        return await files.OpenAsync(c.UserId, c.In.Id, clean, c.Ct) is { } open ? new SiteFileOpen(open.FullPath, open.File) : Error.NotFound();
    }
}
