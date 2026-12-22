using Base.Service;
using Base.Ui;

namespace Pages.Sites;

/// <summary>Restores a deleted site as a draft: the post of the button on <see cref="DeletedSitesPage"/> and of "Undo" in the toast after a delete. The same service the "what my AI did" page uses (<see cref="RestoreSite"/>).</summary>
[Page("/deleted/{id:guid}/restore", PagesHost.Perm.SitesWrite, MaxBody = 4096, PostOnly = true)]
public sealed class DeletedSiteRestorePage(RestoreSite restore) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = (c.RouteGuid("id") ?? Guid.Empty).ToString("D");
        var r = await c.Run(restore, new AiArchived("site", id, "{}"));
        if (r.Ok) return PageResult.Redirect("/sites/" + id, "hint.site_restored");
        return r.Error!.Code == "name_taken" ? PageResult.Redirect("/deleted?taken=1") : PageResult.From(r.Error!);
    }

    public override void Define(PageBody page) => page.Title("sites.deleted.restore");
}
