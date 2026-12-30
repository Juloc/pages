using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>
/// Makes the files of a site exactly the files of one of its saved states (from <c>read_site_versions</c>): files that were added since are removed, changed and removed ones come back. The files it replaces are kept in a new state, whose id is
/// the answer (<c>undo_site_change</c> takes it back). A state of another site, or of somebody else, answers like one that does not exist (DATA-03). Routine: nothing is lost.
/// </summary>
[Tool]
public sealed class RestoreSiteVersion(SiteVersionStore versions, SiteRestorer restorer) : Service<RestoreVersion, BackOutcome>
{
    public override ServiceInfo Info => new(Op.Write, PagesHost.Perm.SitesWrite) { Undo = typeof(UndoSiteChange), GoesOut = false };

    protected override async ValueTask<Result<BackOutcome>> Run(Call<RestoreVersion> c)
    {
        if (await versions.FindAsync(c.UserId, c.In.StateId, c.Ct) is not { } state || state.SiteId != c.In.Id) return Error.NotFound();
        var target = await versions.FilesOfAsync(c.UserId, state.Id, c.Ct);
        return await restorer.BringBackAsync(c.UserId, state.SiteId, target, null, "restore_site_version", c.Ct, SiteActor.Of(c.Caller));
    }
}
