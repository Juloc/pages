using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>
/// The tool <c>write_site_file</c>: writes one text file of a site, new or changed, and keeps all others. The one change is one state, named in <c>id</c>, which <c>undo_site_change</c> takes back; so it is routine (see <see cref="ReplaceSiteFiles"/>).
/// </summary>
[Tool(Main = true)]
public sealed class WriteSiteFile(SiteStore store, SiteFileStore files) : Service<TextFileWrite, FilesWritten>
{
    public override ServiceInfo Info => new(Op.Write, PagesHost.Perm.SitesWrite) { Undo = typeof(UndoSiteChange), GoesOut = false };

    protected override async ValueTask<Result<FilesWritten>> Run(Call<TextFileWrite> c)
    {
        if (await store.FindAsync(c.UserId, c.In.Id, c.Ct) is null) return Error.NotFound();
        return await WriteSiteFiles.AddAsync(files, c.UserId, c.In.Id, [new ReplaceFile(c.In.Path, c.In.Text)], "write_site_file", SiteActor.Of(c.Caller), c.Ct);
    }
}
