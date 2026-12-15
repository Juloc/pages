using Base.Core;
using Base.Ui;

namespace Pages.Sites;

/// <summary>The publishing card of <see cref="SitePage"/>: the state in one line and, only when something is wrong, the route at the proxy, both as a live region, publish or take back, preview. Its own file so the files and the publishing can change apart.</summary>
public sealed partial class SitePage
{
    private Card PublishCard(string address)
    {
        var published = _site.State == "published";
        return new Card("sites.publishing",
            PublishParts(address, published));
    }

    private IComponent[] PublishParts(string address, bool published)
    {
        var state = new LiveRegion(RouteLive.Region, address + "/route", RouteLive.Stream, new RouteStatus(_site, _route, _canWrite));
        if (!_canWrite) return [state];
        var buttons = new List<IComponent>();
        // without a domain a site has no address: no publish button (the route box says what is needed); a site that is already published can still be taken back
        if (published) buttons.Add(new PostButton(address, "sites.unpublish") { Kind = ButtonKind.Outline, Mini = false, Name = "do", Value = "unpublish" });
        else if (_route.Host is not null) buttons.Add(new PostButton(address, "sites.publish") { Kind = ButtonKind.Primary, Mini = false, IconName = Ic.Check, Name = "do", Value = "publish" });
        if (_route.PreviewAvailable) buttons.Add(new PostButton(address + "/preview", "sites.preview") { NewTab = true, Kind = ButtonKind.Outline, Mini = false, IconName = "external" });
        // no row without a button; a missing preview host is explained on the settings page, not here (review U-5)
        return buttons.Count == 0 ? [state] : [state, new El(Tag.Div, [.. buttons]).Class("cluster")];
    }
}
