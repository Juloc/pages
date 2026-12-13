using Base.Core;
using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// One site (<c>/sites/{id}</c>): publishing (state, the route at the proxy as a live region, publish or take back, preview), the files (a table whose rows open the editor or the download and hold the other actions in one menu, the upload with <see cref="FileDrop"/> for files and for a folder, a new file,
/// the limits as meters), and the switches of the site. The buttons are small forms that post to this page with <c>do</c> saying which (publish, unpublish, ask, check, settings); rename, delete, upload and preview are pages of their own.
/// Three service calls (the site, its files, its route); the files and the route are <c>Execute</c> services around the old stores, which keep their own connections, so the budget names the trips (docs/DECISIONS.md).
/// </summary>
[Page("/sites/{id:guid}", PagesHost.Perm.SitesRead, MaxBody = 4096)]
[Budget(Calls = 3, Trips = 9)]     // ReadSiteFiles and ReadRoute run the stores of 0.x with their own connections (fconns); every store call is one trip
public sealed partial class SitePage(ReadSite readSite, ReadSiteFiles readFiles, ReadRoute readRoute, PublishSite publish, UnpublishSite unpublish, AskRoute ask, CheckRoute check, UpdateSite update) : Page
{
    /// <summary>How many files one page of the table shows; a site holds at most 2000.</summary>
    public const int FilesPerPage = 40;

    private Site _site = default!;
    private RouteInfo _route = default!;
    private List<SiteFile> _files = [];
    private string? _next;
    private bool _canWrite;
    private string _after = "";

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
        // sorted here by ordinal compare (the collation of the database is not ours to rely on), and the page starts at the first path after `after`, so a path that is gone still shows the right page (review U-3)
        _after = SiteBack.After(c);
        var all = files.Value.OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
        var start = _after.Length == 0 ? 0 : all.FindIndex(f => string.CompareOrdinal(f.Path, _after) > 0);
        if (start < 0) start = all.Count;
        _files = [.. all.Skip(start).Take(FilesPerPage)];
        _next = start + FilesPerPage < all.Count ? _files[^1].Path : null;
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
        page.Add(PublishCard(address));
        page.Add(new Card("app.files.title", FilesBody(address)));
        page.Add(new Card("sites.settings", SettingsBody(address)));
        if (_canWrite) page.Add(new ActionBar(null, null, new LinkButton(address + "/new-file", "files.new", ButtonKind.Primary) { IconName = Ic.Plus }));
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
