using Base.Core;
using Base.Ui;

namespace Pages.Sites;

/// <summary>"New file" (<c>/sites/{id}/new-file</c>): a path with folders, for example <c>css/site.css</c>. It makes an empty file and leads to the editor when it is a text file, else back to the site.</summary>
[Page("/sites/{id:guid}/new-file", PagesHost.Perm.SitesWrite, MaxBody = 4096)]
public sealed class SiteNewFilePage(ReadSiteRow read, WriteSiteFile write) : Page
{
    private Guid _id;

    public override async ValueTask Load(PageContext c)
    {
        _id = c.RouteGuid("id") ?? Guid.Empty;
        // an unknown site gets no dialog (review U-15)
        var site = await c.Run(read, _id);
        if (!site.Ok) c.Fail(site.Error!);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var result = await c.Run(write, new SiteFileWrite(id, form.Get("path"), new MemoryStream([]), 0, CreateOnly: true));
        if (result.Ok)
            return ReadEditorText.Offers(result.Value.Type, result.Value.Bytes)
                ? PageResult.Redirect("/sites/" + id.ToString("D") + "/edit?path=" + Uri.EscapeDataString(result.Value.Path), "hint.file_made")
                : PageResult.Redirect("/sites/" + id.ToString("D"), "hint.file_made");
        if (result.Error!.Code is "path_invalid" or "path_conflict") { var v = new Validator(); v.Fail("path", result.Error.Code); return PageResult.ShowAgain(v.Error!); }
        return Answer.Of(result.Error);
    }

    public override void Define(PageBody page)
    {
        const string id = "dialog-form";
        var back = "/sites/" + _id.ToString("D");
        page.Title("files.new").AddDialog(new DialogCard("files.new", back,
            [new Form(back + "/new-file", new FormControl("path", "files.field.path", Form, maxLength: 1024).Required().Raw().Hints("off").Hint("files.field.path_hint")) { Id = id }],
            [],
            [new LinkButton(back, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button("files.create", ButtonKind.Primary) { FormId = id, IconName = Ic.Check }]));
    }
}
