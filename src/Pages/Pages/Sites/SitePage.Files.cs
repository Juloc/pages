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
            new UsageMeter(_site.Bytes, SiteLimits.MaxSite) { Tone = Tone(_site.Bytes, SiteLimits.MaxSite) },
        };
        // the count of files only when it is near its limit (80 % and more): far from it the meter says nothing a person needs (P-11)
        if (_site.Files * 100L >= SiteLimits.MaxFiles * 80L)
            parts.Add(new Meter(_site.Files, SiteLimits.MaxFiles) { LabelKey = "files.count", TextKey = "files.count_text", Tone = Tone(_site.Files, SiteLimits.MaxFiles) });
        parts.Add(new El(Tag.P, new T("files.limits")).Class("muted"));
        if (_canWrite)
            parts.Add(new El(Tag.Div,
                new FileDrop(address + "/upload", "files") { Multiple = true, Id = "drop-files", HintKey = "app.files.drop_hint", SubmitKey = "app.files.upload" },
                new FileDrop(address + "/upload", "folder") { Folder = true, Id = "drop-folder", HintKey = "files.drop_hint_folder", SubmitKey = "files.upload_folder" }).Class("drops"));
        Column<SiteFile>[] columns =
        [
            new("files.col.path", static (ref Html h, SiteFile f) => h.Text(f.Path)) { Wrap = true, Link = (ref Html h, SiteFile f) => h.Set(Attr.Href, FileAddress(address, f)) },
            new("app.files.col.size", static (ref Html h, SiteFile f) => h.Bytes(f.Bytes)) { End = true },
        ];
        parts.Add(new Table<SiteFile>(_files, columns, "files.none") { LabelKey = "app.files.title", Actions = (ref Html h, SiteFile f) => RowActions(ref h, f, address) });
        parts.Add(new Pager(_next is { } next ? address + "?after=" + Uri.EscapeDataString(next) : null));
        return new El(Tag.Div, [.. parts]).Class("stack");
    }

    private static string Tone(long value, long max) => value * 100 >= max * 95 ? "danger" : value * 100 >= max * 80 ? "warn" : "";

    internal static string FileAddress(string address, SiteFile f) => address + "/file?path=" + Uri.EscapeDataString(f.Path);

    private void RowActions(ref Html h, SiteFile f, string address)
    {
        var q = "?path=" + Uri.EscapeDataString(f.Path);
        if (ContentTypes.IsText(f.Type) && f.Bytes <= ReadSiteText.MaxBytes && _canWrite) FileRowActions.Link(ref h, address + "/edit" + q, "common.edit", Ic.Edit);
        FileRowActions.Link(ref h, address + "/download" + q, "app.files.download", "download");
        if (_canWrite)
        {
            FileRowActions.Link(ref h, address + "/move" + q, "files.rename", "folder");
            FileRowActions.Link(ref h, address + "/delete-file" + q, "common.delete", Ic.Trash, danger: true);
        }
    }
}
