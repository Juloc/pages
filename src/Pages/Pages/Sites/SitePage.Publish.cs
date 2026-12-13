using Base.Core;
using Base.Ui;

namespace Pages.Sites;

/// <summary>The publishing card of <see cref="SitePage"/>: the state, the route at the proxy as a live region, publish or take back, preview. Its own file so the files and the publishing can change apart.</summary>
public sealed partial class SitePage
{
    private Card PublishCard(string address)
    {
        var published = _site.State == "published";
        return new Card("sites.publishing",
            new El(Tag.Div, new El(Tag.Div, new Badge(RouteWords.PublishedKey(_site), RouteWords.PublishedKind(_site))).Class("cluster"), new El(Tag.P, new T(published ? "sites.published_text" : "sites.draft_text")).Class("muted")).Class("stack").Class("s"),
            new LiveRegion(RouteLive.Region, address + "/route", RouteLive.Stream, new RouteStatus(_site, _route)),
            PublishButtons(address, published));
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
}
