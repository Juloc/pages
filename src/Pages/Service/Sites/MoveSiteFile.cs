using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>Renames or moves a file or folder of a site; nothing is overwritten. One change, one state (the answer's <c>id</c>, which <c>undo_site_change</c> takes back), so it is routine.</summary>
[Tool]
public sealed class MoveSiteFile(SiteStore store, SiteFileStore files) : Service<MoveRequest, FileChange>
{
    public override ServiceInfo Info => new(Op.Write, PagesHost.Perm.SitesWrite) { Undo = typeof(UndoSiteChange), GoesOut = false };

    protected override Error? Validate(MoveRequest input) => SitePaths.Normalize(input.From) is null || SitePaths.Normalize(input.To) is null ? ReadSiteFile.PathInvalid : null;

    protected override async ValueTask<Result<FileChange>> Run(Call<MoveRequest> c)
    {
        var (from, to) = (SitePaths.Normalize(c.In.From)!, SitePaths.Normalize(c.In.To)!);
        if (await store.FindAsync(c.UserId, c.In.Id, c.Ct) is null) return Error.NotFound();
        var done = await files.ChangeAsync(c.UserId, c.In.Id, c.Recording ? "move_site_file" : "page", change => change.MoveAsync(from, to), c.Ct, SiteActor.Of(c.Caller));
        return done.Value.Ok ? new FileChange(done.State) : done.Value.Error!;
    }
}
