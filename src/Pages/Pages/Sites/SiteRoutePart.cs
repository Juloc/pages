using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// The route state of one site as a part: the same markup the site page writes inside its live region (<see cref="RouteStatus"/>). The region asks for it when the route job tells that a state changed (<c>LiveHub.PublishRegion</c>);
/// opened in a browser by hand it is a small page. Two service calls (the site, its route).
/// </summary>
[Part("/sites/{id:guid}/route", PagesHost.Perm.SitesRead)]
[Budget(Calls = 2, Trips = 7)]     // ReadRoute is an Execute service around the old stores (they keep their own connection), so the trips are the stores' own, see docs/DECISIONS.md
public sealed class SiteRoutePart(ReadSiteRow readSite, ReadRoute readRoute) : Part
{
    private Site _site = default!;
    private RouteInfo _route = default!;
    private bool _canWrite;

    public override string? TitleKey => "sites.route.title";

    public override async ValueTask Load(PageContext c)
    {
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var site = await c.Run(readSite, id);
        if (!site.Ok) { c.Fail(site.Error!); return; }
        var route = await c.Run(readRoute, id);
        if (!route.Ok) { c.Fail(route.Error!); return; }
        (_site, _route) = (site.Value, route.Value);
        _canWrite = c.Allows(PagesHost.Perm.SitesWrite);
    }

    public override IComponent Define() => new RouteStatus(_site, _route, _canWrite);
}
