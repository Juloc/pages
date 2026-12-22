using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// The text editor (<c>/sites/{id}/edit?path=</c>): a textarea in a form, saved by a post. Only a text file up to 2 MB is offered; anything else is "not editable". A browser sends the line breaks of a textarea as CR LF, so the text is saved with LF.
/// The page takes a body of 3 MB (the file's 2 MB, the form's own fields, the encoding of the text).
/// </summary>
[Page("/sites/{id:guid}/edit", PagesHost.Perm.SitesWrite, MaxBody = 3 * 1024 * 1024)]
public sealed class SiteEditPage(ReadEditorText read, WriteSiteFile write) : Page
{
    private string _path = "";
    private string _text = "";
    private Guid _id;
    private string _after = "";

    public override async ValueTask Load(PageContext c)
    {
        _id = c.RouteGuid("id") ?? Guid.Empty;
        _path = c.Query("path") ?? "";
        _after = SiteBack.After(c);
        var result = await c.Run(read, new SitePath(_id, _path));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        (_path, _text) = (result.Value.Path, result.Value.Text);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var bytes = System.Text.Encoding.UTF8.GetBytes(form.Get("text").Replace("\r\n", "\n"));
        var result = await c.Run(write, new SiteFileWrite(id, c.Query("path"), new MemoryStream(bytes), bytes.Length));
        return result.Ok ? PageResult.Redirect(SiteBack.To(id, SiteBack.After(c)), "hint.file_saved") : Answer.Of(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var address = "/sites/" + _id.ToString("D");
        var back = SiteBack.To(_id, _after);
        const string id = "editor-form";
        page.TitleOf(_path).Back(back);
        // the heading names the file in every size: "index.html bearbeiten" (P-08)
        page.Add(new El(Tag.H2, new Say("files.edit_title", ("path", _path))));
        page.Add(new Form(address + "/edit?path=" + Uri.EscapeDataString(_path) + SiteBack.Extra(_after),
            new FormControl("text", "files.field.text", Form, ControlKind.Multiline, maxLength: (int)ReadEditorText.MaxBytes, start: _text).LabelHidden("files.editor_empty").Raw(),
            new El(Tag.Div,
                new LinkButton(back, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X },
                new Button("common.save", ButtonKind.Primary) { IconName = Ic.Check }).Class("form-actions")) { Id = id });
    }
}
