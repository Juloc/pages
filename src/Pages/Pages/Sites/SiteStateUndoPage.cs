using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// "Undo" of the toast after a state was brought back: a post to <see cref="UndoSiteChange"/> with the state that the restore saved. It works while the site is still as that left it; a second press, or a later change of the files,
/// leaves them as they are and says so.
/// </summary>
[Page("/sites/{id:guid}/states/{state:guid}/undo", PagesHost.Perm.SitesWrite, MaxBody = 4096, PostOnly = true)]
public sealed class SiteStateUndoPage(UndoSiteChange undo) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var back = "/sites/" + (c.RouteGuid("id") ?? Guid.Empty).ToString("D") + "/states";
        var r = await c.Run(undo, c.RouteGuid("state") ?? Guid.Empty);
        if (r.Ok) return PageResult.Redirect(back, "hint.state_undone");
        return r.Error!.Code is "site.changed_since" or "site.nothing_before" ? PageResult.Redirect(back, "hint.state_undo_late") : PageResult.From(r.Error!);
    }

    public override void Define(PageBody page) => page.Title("common.undo");
}
