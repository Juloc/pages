using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>
/// Deletes one file or folder of a site. Dangerous (a delete always asks a person), so the base allows it no undo mark; the state before is kept all the same, and the answer's <c>id</c> is the new state: <c>undo_site_change</c> or <c>restore_site_version</c> brings the files back.
/// </summary>
[Tool]
public sealed class DeleteSiteFile(SiteStore store, SiteFileStore files) : Service<SitePath, FileChange>
{
    public override ServiceInfo Info => new(Op.Write, PagesHost.Perm.SitesWrite) { Danger = Danger.Dangerous, GoesOut = true };

    protected override Error? Validate(SitePath input) => SitePaths.Normalize(input.Path) is null ? ReadSiteFile.PathInvalid : null;

    protected override async ValueTask<Result<FileChange>> Run(Call<SitePath> c)
    {
        var clean = SitePaths.Normalize(c.In.Path)!;
        if (await store.FindAsync(c.UserId, c.In.Id, c.Ct) is null) return Error.NotFound();
        var done = await files.ChangeAsync(c.UserId, c.In.Id, c.Recording ? "delete_site_file" : "page", change => change.DeleteAsync(clean), c.Ct, SiteActor.Of(c.Caller));
        return done.Value ? new FileChange(done.State) : Error.NotFound();
    }
}
