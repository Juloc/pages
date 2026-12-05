using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// The question before a site is deleted for good (DIALOG-01). Deleting a site is a step-up (AUTH-15): the service asks for a fresh proof, the pipeline leads to the confirm page and, after the proof, runs this post again, so one press is enough.
/// </summary>
[Page("/sites/{id:guid}/delete", PagesHost.Perm.SitesWrite, MaxBody = 4096)]
public sealed class SiteDeletePage(ReadSite read, DeleteSite delete) : Page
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
        return result.Ok ? PageResult.Redirect("/", "hint.site_deleted") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("sites.delete_title").AddDialog(new Confirm("sites.delete_title", "sites.delete_text", "name", _site.Name, "common.delete", $"/sites/{_site.Id:D}/delete", $"/sites/{_site.Id:D}") { IconName = Ic.Trash });
}
