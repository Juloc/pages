using Base.Ui;

namespace Pages.Sites;

/// <summary>The question before a file or a folder is deleted (<c>/sites/{id}/delete-file?path=</c>); a folder takes everything in it along.</summary>
[Page("/sites/{id:guid}/delete-file", PagesHost.Perm.SitesWrite, MaxBody = 4096)]
[Budget(Calls = 2, Trips = 5)]     // ReadSiteFiles runs the old store with its own connection (fconns), as the file page does
public sealed class SiteDeleteFilePage(DeleteSiteFile delete, ReadSiteFiles readFiles) : Page
{
    private Guid _id;
    private string _path = "";
    private bool _folder;
    private string _after = "";

    public override async ValueTask Load(PageContext c)
    {
        _id = c.RouteGuid("id") ?? Guid.Empty;
        _path = c.Query("path") ?? "";
        _after = SiteBack.After(c);
        // the sentence about a folder only when the path is one: no file has exactly this path, and some file lies below it (P-12)
        var files = await c.Run(readFiles, _id);
        if (!files.Ok) { c.Fail(files.Error!); return; }
        var prefix = _path.TrimEnd('/') + "/";
        _folder = !files.Value.Any(f => f.Path == _path) && files.Value.Any(f => f.Path.StartsWith(prefix, StringComparison.Ordinal));
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var result = await c.Run(delete, new SitePath(id, c.Query("path")));
        return result.Ok ? PageResult.Redirect(SiteBack.To(id, SiteBack.After(c)), "hint.file_deleted") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var back = SiteBack.To(_id, _after);
        page.Title("app.files.delete_title").AddDialog(new Confirm("app.files.delete_title", _folder ? "app.files.delete_text_folder" : "app.files.delete_text", "path", _path, "common.delete", "/sites/" + _id.ToString("D") + "/delete-file?path=" + Uri.EscapeDataString(_path) + SiteBack.Extra(_after), back) { IconName = Ic.Trash });
    }
}
