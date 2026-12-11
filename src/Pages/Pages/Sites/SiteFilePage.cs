using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// One file of a site (<c>/sites/{id}/file?path=</c>): its path, size and type with the ways on: edit (a text file), download, rename or move, delete. On a wide screen the same ways stand as icons in the row of the table; on a phone the row leads here,
/// because a row shows only its main action there (MOBILE-02). The file is read from the list of the site, so it is the person's own (DATA-03).
/// </summary>
[Page("/sites/{id:guid}/file", PagesHost.Perm.SitesRead, MaxBody = 4096)]
[Budget(Calls = 2, Trips = 5)]     // ReadSiteFiles runs the old store with its own connection (fconns), see docs/DECISIONS.md
public sealed class SiteFilePage(ReadSite readSite, ReadSiteFiles readFiles) : Page
{
    private Site _site = default!;
    private SiteFile _file = default!;
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows(PagesHost.Perm.SitesWrite);
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var site = await c.Run(readSite, id);
        if (!site.Ok) { c.Fail(site.Error!); return; }
        var files = await c.Run(readFiles, id);
        if (!files.Ok) { c.Fail(files.Error!); return; }
        var path = c.Query("path");
        if (files.Value.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.Ordinal)) is not { } file) { c.Fail(Base.Core.Error.NotFound()); return; }
        (_site, _file) = (site.Value, file);
    }

    private sealed class Facts(SiteFile file) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Dl); h.Class("facts"u8);
            h.Open(Tag.Dt); h.T("app.files.col.size"); h.Close(Tag.Dt);
            h.Open(Tag.Dd); h.Bytes(file.Bytes); h.Close(Tag.Dd);
            h.Open(Tag.Dt); h.T("files.type"); h.Close(Tag.Dt);
            h.Open(Tag.Dd); h.Open(Tag.Code); h.Text(file.Type); h.Close(Tag.Code); h.Close(Tag.Dd);
            h.Close(Tag.Dl);
        }
    }

    public override void Define(PageBody page)
    {
        var address = "/sites/" + _site.Id.ToString("D");
        var q = "?path=" + Uri.EscapeDataString(_file.Path);
        page.TitleOf(_file.Path).Back(address).Layout("narrow stack");
        var buttons = new List<IComponent>();
        if (_canWrite && ContentTypes.IsText(_file.Type) && _file.Bytes <= ReadSiteText.MaxBytes) buttons.Add(new LinkButton(address + "/edit" + q, "common.edit", ButtonKind.Primary) { IconName = Ic.Edit });
        buttons.Add(new LinkButton(address + "/download" + q, "app.files.download", ButtonKind.Outline) { IconName = "download" });
        if (_canWrite)
        {
            buttons.Add(new LinkButton(address + "/move" + q, "files.rename", ButtonKind.Outline) { IconName = "folder" });
            buttons.Add(new LinkButton(address + "/delete-file" + q, "common.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash });
        }
        page.Add(new Card(null, new Facts(_file), new El(Tag.Div, [.. buttons]).Class("cluster")));
    }
}
