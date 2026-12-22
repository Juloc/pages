using Base.Ui;

namespace Pages.Sites;

/// <summary>Renaming a site as a dialog page. A rename moves the route at the proxy (the service sees to it); the files stay where they are, because the folder is named by the id.</summary>
[Page("/sites/{id:guid}/rename", PagesHost.Perm.SitesWrite, MaxBody = 4096)]
public sealed class SiteRenamePage(ReadSiteRow read, UpdateSite update) : Page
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
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var result = await c.Run(update, new SiteUpdate(id, form.Get("name"), null));
        return result.Ok ? PageResult.Redirect("/sites/" + id.ToString("D"), "hint.site_renamed") : Answer.Of(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var back = "/sites/" + _site.Id.ToString("D");
        page.Title("sites.rename").AddDialog(NameDialog.Of("sites.rename", back + "/rename", back, Form, "common.save", _site.Name));
    }
}
