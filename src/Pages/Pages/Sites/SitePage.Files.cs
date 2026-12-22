using Base.Core;
using Base.Ui;

namespace Pages.Sites;

/// <summary>The files card of <see cref="SitePage"/>: the meters, the upload, the table of files with the actions of a row. Its own file so the files and the publishing can change apart.</summary>
public sealed partial class SitePage
{
    private IComponent FilesBody(string address)
    {
        var parts = new List<IComponent>
        {
            new UsageMeter(Current.Bytes, SiteLimits.MaxSite) { Tone = Tone(Current.Bytes, SiteLimits.MaxSite) },
        };
        // the count of files only when it is near its limit (80 % and more): far from it the meter says nothing a person needs (P-11)
        if (Current.Files * 100L >= SiteLimits.MaxFiles * 80L)
            parts.Add(new Meter(Current.Files, SiteLimits.MaxFiles) { LabelKey = "files.count", TextKey = "files.count_text", Tone = Tone(Current.Files, SiteLimits.MaxFiles) });
        parts.Add(new El(Tag.P, new T("files.limits")).Class("muted"));
        if (CanWrite)
            parts.Add(new FileDrop(address + "/upload", "files") { FilesAndFolder = true, Zip = true, SendOnChoose = true, Id = "drop", HintKey = "app.files.drop_hint", SubmitKey = "app.files.upload" });
        Column<SiteFile>[] columns =
        [
            new("files.col.path", static (ref Html h, SiteFile f) => h.Text(f.Path)) { Wrap = true, Link = (ref Html h, SiteFile f) => h.Set(Attr.Href, address + (CanEdit(f) ? "/edit" : "/download") + "?path=" + Uri.EscapeDataString(f.Path) + SiteBack.Extra(_after)) },
            new("app.files.col.size", static (ref Html h, SiteFile f) => h.Bytes(f.Bytes)) { End = true },
        ];
        parts.Add(new Table<SiteFile>(_files, columns, "files.none") { LabelKey = "app.files.title", ShowActionsOnPhone = true, Actions = (ref Html h, SiteFile f) => RowActions(ref h, f, address) });
        parts.Add(new Pager(_next is { } next ? address + "?after=" + Uri.EscapeDataString(next) : null));
        return new El(Tag.Div, [.. parts]).Class("stack");
    }

    private static string Tone(long value, long max) => value * 100 >= max * 95 ? "danger" : value * 100 >= max * 80 ? "warn" : "";

    private bool CanEdit(SiteFile f) => CanWrite && ReadEditorText.Offers(f.Type, f.Bytes);

    private void RowActions(ref Html h, SiteFile f, string address)
    {
        var q = "?path=" + Uri.EscapeDataString(f.Path) + SiteBack.Extra(_after);
        var items = new List<MenuItem>();
        // the tap on the row is the editor, or the download when the file cannot be edited: the menu holds the other actions only (review U-4)
        if (CanEdit(f)) items.Add(MenuItem.Link("app.files.download", address + "/download" + q, "download"));
        if (CanWrite)
        {
            items.Add(MenuItem.Link("files.rename", address + "/move" + q, "folder"));
            items.Add(MenuItem.Link("common.delete", address + "/delete-file" + q, Ic.Trash, danger: true));
        }
        if (items.Count > 0) new Menu("files.more", [.. items]).Write(ref h);
    }
}
