using Base.Core;
using Base.Ui;

namespace Pages.Sites;

/// <summary>Renames or moves a file or a folder (<c>/sites/{id}/move?path=</c>): the new path, checked as every path is (<see cref="SitePaths.Normalize"/>); a wrong one is named at the field.</summary>
[Page("/sites/{id:guid}/move", PagesHost.Perm.SitesWrite, MaxBody = 4096)]
public sealed class SiteMovePage(MoveSiteFile move, ReadSitePathKind readKind) : Page
{
    private string _path = "";
    private Guid _id;
    private string _after = "";

    public override async ValueTask Load(PageContext c)
    {
        _id = c.RouteGuid("id") ?? Guid.Empty;
        _path = c.Query("path") ?? "";
        _after = SiteBack.After(c);
        // a missing or unknown path, or an unknown site, is not found (review U-15)
        var kind = await c.Run(readKind, new SitePath(_id, _path));
        if (!kind.Ok) { c.Fail(kind.Error!); return; }
        if (kind.Value == PathKind.None) c.Fail(Error.NotFound());
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var result = await c.Run(move, new MoveRequest(id, c.Query("path"), form.Get("to")));
        if (result.Ok) return PageResult.Redirect(SiteBack.To(id, SiteBack.After(c)), "hint.file_moved");
        // a path that is not allowed, or taken, belongs at the field
        if (result.Error!.Code is "path_invalid" or "path_conflict") { var v = new Validator(); v.Fail("to", result.Error.Code); return PageResult.ShowAgain(v.Error!); }
        return Answer.Of(result.Error);
    }

    public override void Define(PageBody page)
    {
        const string id = "dialog-form";
        var back = SiteBack.To(_id, _after);
        var address = "/sites/" + _id.ToString("D") + "/move?path=" + Uri.EscapeDataString(_path) + SiteBack.Extra(_after);
        page.Title("files.rename").AddDialog(new DialogCard("files.rename", back,
            [new Form(address, new FormControl("to", "files.field.path", Form, maxLength: 1024, start: _path).Required().Raw().Hints("off").Hint("files.field.path_hint")) { Id = id }],
            [],
            [new LinkButton(back, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button("common.save", ButtonKind.Primary) { FormId = id, IconName = Ic.Check }]));
    }
}
