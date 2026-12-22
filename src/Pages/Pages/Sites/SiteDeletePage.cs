using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// The short question before a site is deleted (DIALOG-01): it is off the net at once and kept for 30 days (<see cref="DeleteSite"/>). No step-up.
/// </summary>
[Page("/sites/{id:guid}/delete", PagesHost.Perm.SitesWrite, MaxBody = 4096)]
public sealed class SiteDeletePage(ReadSiteRow read, DeleteSite delete) : Page
{
    private Site _site = default!;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, c.RouteGuid("id") ?? Guid.Empty);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _site = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(delete, c.RouteGuid("id") ?? Guid.Empty);
        var id = c.RouteGuid("id") ?? Guid.Empty;
        return result.Ok ? PageResult.Redirect("/", "hint.site_deleted", action: new HintAction($"/deleted/{id:D}/restore", "common.undo", Post: true)) : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("sites.delete_title").AddDialog(new ConfirmDialog("sites.delete_title", [new Muted(new Say("sites.delete_text", ("name", _site.Name)))], "common.delete", $"/sites/{_site.Id:D}/delete", $"/sites/{_site.Id:D}", problem: Form.Problem));
}
