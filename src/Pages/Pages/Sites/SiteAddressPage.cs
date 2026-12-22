using Base.Core;
using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// The tab "address" of one site: publishing (state, the route at the proxy as a live region, publish or take back, preview) and the switches of the site. The buttons are small forms that post to this page with <c>do</c> saying which
/// (publish, unpublish, ask, check, settings); preview is a page of its own.
/// </summary>
[Page("/sites/{id:guid}/address", PagesHost.Perm.SitesRead, MaxBody = 4096)]
[Budget(Calls = 2, Trips = 7)]     // ReadRoute runs the stores of 0.x with their own connections (fconns), see docs/DECISIONS.md
public sealed class SiteAddressPage(ReadSiteRow readSite, ReadRoute readRoute, PublishSite publish, UnpublishSite unpublish, AskRouteAgain ask, CheckRoute check, UpdateSite update) : SiteTabPage(readSite, readRoute)
{
    private const int MaxQrBytes = 213;     // what the base's Qr holds

    public override async ValueTask Load(PageContext c) => await LoadSite(c);

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = SiteId(c);
        var back = "/sites/" + id.ToString("D") + "/address";
        switch (form.Get("do"))
        {
            case "publish": { var r = await c.Run(publish, id); return r.Ok ? PageResult.Redirect(back, "hint.site_published") : PageResult.From(r.Error!); }
            case "unpublish": { var r = await c.Run(unpublish, id); return r.Ok ? PageResult.Redirect(back, "hint.site_taken_back") : PageResult.From(r.Error!); }
            case "ask": { var r = await c.Run(ask, id); return r.Ok ? PageResult.Redirect(back, "hint.route_asked") : PageResult.From(r.Error!); }
            case "check": { var r = await c.Run(check, id); return r.Ok ? PageResult.Redirect(back, "hint.route_checking") : PageResult.From(r.Error!); }
            case "settings":
            {
                // a switch that is off posts nothing: the form always sends both
                var r = await c.Run(update, new SiteUpdate(id, form.Get("external") == "1", form.Get("fallbackIndex") == "1"));
                return r.Ok ? PageResult.Redirect(back, "hint.saved") : PageResult.From(r.Error!);
            }
            default: return PageResult.Fail(Error.Invalid("invalid", "Unknown action."));
        }
    }

    public override void Define(PageBody page)
    {
        Frame(page, SiteTab.Address);
        // the QR code of a published address beside the publishing part (under it on a phone)
        var publishing = PublishParts();
        page.Add(new Card("sites.publishing", QrPart() is { } qr ? [new PanelRow((2, new El(Tag.Div, publishing).Class("stack")), (1, qr))] : publishing));
        page.Add(new Card("sites.settings", SettingsBody()));
        Actions(page);
    }

    private IComponent[] PublishParts()
    {
        var published = Current.State == "published";
        var state = new LiveRegion(RouteLive.Region, Root + "/route", RouteLive.Stream, new RouteStatus(Current, Route, CanWrite));
        if (!CanWrite) return [state];
        var buttons = new List<IComponent>();
        // without a domain a site has no address: no publish button (the route box says what is needed); a site that is already published can still be taken back
        if (published) buttons.Add(new PostButton(Root + "/address", "sites.unpublish") { Kind = ButtonKind.Outline, Mini = false, Name = "do", Value = "unpublish" });
        else if (Route.Host is not null) buttons.Add(new PostButton(Root + "/address", "sites.publish") { Kind = ButtonKind.Primary, Mini = false, IconName = Ic.Check, Name = "do", Value = "publish" });
        if (Route.PreviewAvailable) buttons.Add(new PostButton(Root + "/preview", "sites.preview") { NewTab = true, Kind = ButtonKind.Outline, Mini = false, IconName = "external" });
        // no row without a button; a missing preview host is explained on the settings page, not here (review U-5)
        return buttons.Count == 0 ? [state] : [state, new El(Tag.Div, [.. buttons]).Class("cluster")];
    }

    /// <summary>The QR code of the https address with the address as text, or null: for a draft, without a domain, or for an address too long for a code.</summary>
    private IComponent? QrPart()
    {
        if (Current.State != "published" || Route.Host is not { } host) return null;
        var url = SiteAddress.Url(host);
        if (System.Text.Encoding.UTF8.GetByteCount(url) > MaxQrBytes) return null;
        return new El(Tag.Div, new QrCode(url, "sites.qr_label"), new El(Tag.P, new El(Tag.Code, new Text(url))).Class("secret")).Class("stack");
    }

    private IComponent SettingsBody()
    {
        var facts = new Facts(("sites.created", new Moment(Current.CreatedAt)), ("sites.updated", new Moment(Current.UpdatedAt)));
        var notFound = new El(Tag.P, new T(Current.OwnNotFoundPage == true ? "sites.own_404" : "sites.own_404_none")).Class("muted");
        if (!CanWrite) return new El(Tag.Div, notFound, facts).Class("stack");
        const string id = "site-settings";
        return new El(Tag.Div,
            new Form(Root + "/address",
                new HiddenField("do", "settings"),
                new FormSwitch("external", "sites.external", Form, Current.External, "sites.external_hint"),
                new FormSwitch("fallbackIndex", "sites.fallback", Form, Current.FallbackIndex, "sites.fallback_hint"),
                new El(Tag.Div, new Button("common.save", ButtonKind.Primary) { IconName = Ic.Check }).Class("form-actions")) { Id = id },
            notFound,
            facts).Class("stack");
    }
}
