using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>
/// Brings a site back to the state BEFORE one saved state (the id is the one a change answered with, or one from <c>read_site_versions</c>). Only while the site is still as that state left it: when its files changed since, the answer is
/// <c>site.changed_since</c> and nothing is touched (a second undo of the same state is refused that way, it never flips the site back and forth). The undo is a change like any other: it saves a new state, whose id is the answer, so it can be undone too.
/// Routine: nothing is lost, the files it replaces are kept in that new state.
/// </summary>
[Tool(Main = true)]
public sealed class UndoSiteChange(SiteVersionStore versions, SiteRestorer restorer) : Service<Guid, BackOutcome>
{
    public override ServiceInfo Info => new(Op.Write, PagesHost.Perm.SitesWrite) { Undo = typeof(UndoSiteChange), GoesOut = false };

    protected override async ValueTask<Result<BackOutcome>> Run(Call<Guid> c)
    {
        // a state of somebody else, or an id that is no state (also the site id of a change that changed nothing): not found
        if (await versions.FindAsync(c.UserId, c.In, c.Ct) is not { } state) return Error.NotFound();
        if (await versions.PreviousAsync(c.UserId, state, c.Ct) is not { } before) return Error.Conflict("site.nothing_before", "This is the first saved state of the site: there is nothing before it to go back to.");
        var result = await versions.FilesOfAsync(c.UserId, state.Id, c.Ct);
        var target = await versions.FilesOfAsync(c.UserId, before.Id, c.Ct);
        return await restorer.BringBackAsync(c.UserId, state.SiteId, target, result, "undo_site_change", c.Ct, SiteActor.Of(c.Caller));
    }
}
