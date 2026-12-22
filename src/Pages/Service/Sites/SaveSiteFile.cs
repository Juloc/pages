using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>Writes one file of a site from a stream, within the limits (50 MB a file, 200 MB and 2000 files a site). The path is untrusted: <see cref="SitePaths.Normalize"/> refuses <c>..</c>, a leading <c>/</c>, dot-files and the rest.</summary>
[NoTool("takes a stream from a page; a model writes with write_site_file and write_site_files")]
public sealed class SaveSiteFile(SiteStore store, SiteFileStore files) : Service<SiteFileWrite, SiteFile>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesWrite);

    protected override Error? Validate(SiteFileWrite input) => SitePaths.Normalize(input.Path) is null ? ReadSiteFile.PathInvalid : null;

    protected override async ValueTask<Result<SiteFile>> Run(Call<SiteFileWrite> c)
    {
        var clean = SitePaths.Normalize(c.In.Path)!;
        if (await store.FindAsync(c.UserId, c.In.Id, c.Ct) is null) return Error.NotFound();
        var written = await files.WriteAsync(c.UserId, c.In.Id, clean, c.In.Body, c.In.Length, c.In.CreateOnly, c.Ct, by: SiteActor.Of(c.Caller));
        if (written.Ok) c.Wrote();
        return written;
    }
}
