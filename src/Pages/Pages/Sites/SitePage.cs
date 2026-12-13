using Base.Core;
using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// One site (<c>/sites/{id}</c>): publishing (state, the route at the proxy as a live region, publish or take back, preview), the files (a table with the quiet actions of a row, the upload with <see cref="FileDrop"/> for files and for a folder, a new file,
/// the limits as meters), and the switches of the site. The buttons are small forms that post to this page with <c>do</c> saying which (publish, unpublish, ask, check, settings); rename, delete, upload and preview are pages of their own.
/// Three service calls (the site, its files, its route); the files and the route are <c>Execute</c> services around the old stores, which keep their own connections, so the budget names the trips (docs/DECISIONS.md).
/// </summary>
[Page("/sites/{id:guid}", PagesHost.Perm.SitesRead, MaxBody = 4096)]
[Budget(Calls = 3, Trips = 9)]     // ReadSiteFiles and ReadRoute run the stores of 0.x with their own connections (fconns); every store call is one trip
public sealed class SitePage(ReadSite readSite, ReadSiteFiles readFiles, ReadRoute readRoute, PublishSite publish, UnpublishSite unpublish, AskRoute ask, CheckRoute check, UpdateSite update) : Page
{
    /// <summary>How many files one page of the table shows; a site holds at most 2000.</summary>
    public const int FilesPerPage = 40;

    private Site _site = default!;
    private RouteInfo _route = default!;
    private List<SiteFile> _files = [];
    private string? _next;
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows(PagesHost.Perm.SitesWrite);
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var site = await c.Run(readSite, id);
        if (!site.Ok) { c.Fail(site.Error!); return; }
        var files = await c.Run(readFiles, id);
        if (!files.Ok) { c.Fail(files.Error!); return; }
        var route = await c.Run(readRoute, id);
        if (!route.Ok) { c.Fail(route.Error!); return; }
        (_site, _route) = (site.Value, route.Value);
        // the table shows one page of the list by the path of the last row (the list is the site's own, at most 2000 rows, in the order of the database)
        var start = 0;
        if (c.Query("after") is { Length: > 0 } after) for (var i = 0; i < files.Value.Count; i++) if (string.Equals(files.Value[i].Path, after, StringComparison.Ordinal)) { start = i + 1; break; }
        _files = [.. files.Value.Skip(start).Take(FilesPerPage)];
        _next = start + FilesPerPage < files.Value.Count ? _files[^1].Path : null;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var back = "/sites/" + id.ToString("D");
        switch (form.Get("do"))
        {
            case "publish": { var r = await c.Run(publish, id); return r.Ok ? PageResult.Redirect(back, "hint.site_published") : PageResult.From(r.Error!); }
            case "unpublish": { var r = await c.Run(unpublish, id); return r.Ok ? PageResult.Redirect(back, "hint.site_taken_back") : PageResult.From(r.Error!); }
            case "ask": { var r = await c.Run(ask, id); return r.Ok ? PageResult.Redirect(back, "hint.route_asked") : PageResult.From(r.Error!); }
            case "check": { var r = await c.Run(check, id); return r.Ok ? PageResult.Redirect(back, "hint.route_checking") : PageResult.From(r.Error!); }
            case "settings":
            {
                // a switch that is off posts nothing: the form always sends both
                var r = await c.Run(update, new SiteUpdate(id, null, form.Get("external") == "1", form.Get("fallbackIndex") == "1"));
                return r.Ok ? PageResult.Redirect(back, "hint.saved") : PageResult.From(r.Error!);
            }
            default: return PageResult.Fail(Error.Invalid("invalid", "Unknown action."));
        }
    }

    public override void Define(PageBody page)
    {
        var id = _site.Id.ToString("D");
        var address = "/sites/" + id;
        page.TitleOf(_site.Name).Back("/");
        if (_canWrite)
        {
            page.Action(new LinkButton(address + "/rename", "sites.rename", ButtonKind.Quiet) { IconName = Ic.Edit, IconOnly = true });
            page.Action(new LinkButton(address + "/delete", "common.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash, IconOnly = true });
        }
        var published = _site.State == "published";
        page.Add(new Card("sites.publishing",
            new El(Tag.Div, new El(Tag.Div, new Badge(RouteWords.PublishedKey(_site), RouteWords.PublishedKind(_site))).Class("cluster"), new El(Tag.P, new T(published ? "sites.published_text" : "sites.draft_text")).Class("muted")).Class("stack").Class("s"),
            new LiveRegion(RouteLive.Region, address + "/route", RouteLive.Stream, new RouteStatus(_site, _route)),
            PublishButtons(address, published)));
        page.Add(new Card("app.files.title", FilesBody(address)));
        page.Add(new Card("sites.settings", SettingsBody(address)));
        if (_canWrite) page.Add(new ActionBar(null, null, new LinkButton(address + "/new-file", "files.new", ButtonKind.Primary) { IconName = Ic.Plus }));
    }

    private IComponent PublishButtons(string address, bool published)
    {
        if (!_canWrite) return new El(Tag.Div);
        var buttons = new List<IComponent>();
        // without a domain a site has no address: no publish button (the route box says what is needed); a site that is already published can still be taken back
        if (published) buttons.Add(new PostButton(address, "sites.unpublish") { Kind = ButtonKind.Outline, Mini = false, Name = "do", Value = "unpublish" });
        else if (_route.Host is not null) buttons.Add(new PostButton(address, "sites.publish") { Kind = ButtonKind.Primary, Mini = false, IconName = Ic.Check, Name = "do", Value = "publish" });
        if (_route.PreviewAvailable) buttons.Add(new PreviewButton(address + "/preview", "sites.preview"));
        var row = new El(Tag.Div, [.. buttons]).Class("cluster");
        return _route.PreviewAvailable ? row : new El(Tag.Div, row, new El(Tag.P, new T("sites.preview_none")).Class("muted")).Class("stack").Class("s");
    }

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

    private IComponent SettingsBody(string address)
    {
        var facts = new SiteFacts(_site);
        if (!_canWrite) return new El(Tag.Div, facts).Class("stack");
        const string id = "site-settings";
        return new El(Tag.Div,
            new Form(address,
                new HiddenField("do", "settings"),
                new FormSwitch("external", "sites.external", Form, _site.External, "sites.external_hint"),
                new FormSwitch("fallbackIndex", "sites.fallback", Form, _site.FallbackIndex, "sites.fallback_hint"),
                new El(Tag.Div, new Button("common.save", ButtonKind.Primary) { IconName = Ic.Check }).Class("form-actions")) { Id = id },
            facts).Class("stack");
    }
}

/// <summary>When the site was made and last changed.</summary>
internal sealed class SiteFacts(Site site) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Dl); h.Class("facts"u8);
        h.Open(Tag.Dt); h.T("sites.created"); h.Close(Tag.Dt);
        h.Open(Tag.Dd); h.Moment(site.CreatedAt); h.Close(Tag.Dd);
        h.Open(Tag.Dt); h.T("sites.updated"); h.Close(Tag.Dt);
        h.Open(Tag.Dd); h.Moment(site.UpdatedAt); h.Close(Tag.Dd);
        h.Close(Tag.Dl);
    }
}
