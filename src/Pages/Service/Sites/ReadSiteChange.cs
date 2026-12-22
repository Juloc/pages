using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>
/// What one saved state changed against the state before it: the paths added, changed and removed (the first state of a site has everything as added). The base has no text diff yet, so a text file shows no lines, only its name.
/// A state of somebody else answers like one that does not exist (DATA-03).
/// </summary>
[Tool]
public sealed class ReadSiteChange(SiteVersionStore versions) : Service<Guid, SiteChange>
{
    public override ServiceInfo Info => new(Op.Read, PagesHost.Perm.SitesRead);

    protected override async ValueTask<Result<SiteChange>> Run(Call<Guid> c)
    {
        if (await versions.FindAsync(c.UserId, c.In, c.Ct) is not { } state) return Error.NotFound();
        var files = await versions.FilesOfAsync(c.UserId, state.Id, c.Ct);
        var before = await versions.PreviousAsync(c.UserId, state, c.Ct) is { } previous ? await versions.FilesOfAsync(c.UserId, previous.Id, c.Ct) : [];
        var diff = SiteVersionStore.Diff(before, files);
        return new SiteChange(state.Id, state.At, state.Via, diff.Added, diff.Changed, diff.Removed);
    }
}
