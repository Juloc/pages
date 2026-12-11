using Base.Ui;

namespace Pages.Sites;

/// <summary>The question before a file or a folder is deleted (<c>/sites/{id}/delete-file?path=</c>); a folder takes everything in it along.</summary>
[Page("/sites/{id:guid}/delete-file", PagesHost.Perm.SitesWrite, MaxBody = 4096)]
public sealed class SiteDeleteFilePage(DeleteSiteFile delete) : Page
{
    private Guid _id;
    private string _path = "";

    public override ValueTask Load(PageContext c)
    {
        _id = c.RouteGuid("id") ?? Guid.Empty;
        _path = c.Query("path") ?? "";
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var result = await c.Run(delete, new SitePath(id, c.Query("path")));
        return result.Ok ? PageResult.Redirect("/sites/" + id.ToString("D"), "hint.file_deleted") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var back = "/sites/" + _id.ToString("D");
        page.Title("app.files.delete_title").AddDialog(new Confirm("app.files.delete_title", "app.files.delete_text", "path", _path, "common.delete", back + "/delete-file?path=" + Uri.EscapeDataString(_path), back) { IconName = Ic.Trash });
    }
}
