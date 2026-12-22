using System.Globalization;
using Base.Core;
using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// The widget "Seiten" (SHELL-04), a part at <c>/widgets/sites</c> that a desk frames at the tile's size: 1x1 the number of sites online, with a badge for how many have a problem; 2x1 the three sites changed last, each with name and state.
/// Without a site a quiet line. A click opens Pages, a row opens its site, both in a new tab (the desk's frame may not navigate the desk). One service call with one statement. No script and no style of its own.
/// </summary>
[Part(Address, PagesHost.Perm.SitesRead)]
public sealed class SitesWidget(ReadSitesGlance read) : Widget
{
    public const string Address = "/widgets/sites";

    private static readonly string[] Offered = [WidgetSize.Small, WidgetSize.Wide];

    private SitesGlance _glance = new(0, 0, false, []);

    protected override IReadOnlyList<string> Sizes => Offered;

    protected override async ValueTask LoadData(PageContext c)
    {
        var r = await c.Run(read, default);
        if (!r.Ok) { c.Fail(r.Error!); return; }
        _glance = r.Value;
    }

    private static string Num(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static El Open(El link, string href) => link.Set(Attr.Href, href).Set(Attr.Target, "_blank").Set(Attr.Rel, "noopener noreferrer");

    private static El ToPages(params IComponent[] content) => Open(new El(Tag.A, content).Class("wg-link"), "/");

    protected override IComponent Content(string size)
    {
        if (_glance.Last.Count == 0) return ToPages(new QuietLine(Ic.Globe, new T("sites.widget.none")));
        if (size == WidgetSize.Small)
        {
            var online = new WidgetNumber(new Text(Num(_glance.Online)), new T(_glance.Online == 1 ? "sites.widget.online_one" : "sites.widget.online"));
            if (_glance.Problems == 0) return ToPages(online);
            var problems = Badge.Of(new Say(_glance.Problems == 1 ? "sites.widget.problems_one" : "sites.widget.problems", ("n", Num(_glance.Problems))), BadgeKind.Danger);
            return ToPages(online, new El(Tag.Div, problems).Class("cluster"));
        }

        // the head's link is stretched over the whole tile (media-link), the rows lie above it (dd), each row a link of its own without the look of a text link (media-link)
        var parts = new List<IComponent> { Open(new El(Tag.A, new T("nav.sites")).Class("media-link").Class("rm"), "/") };
        foreach (var site in _glance.Last)
            parts.Add(Open(new El(Tag.A, new El(Tag.Span, new Text(site.Name)).Class("g").Class("rn"), State(site)).Class("line").Class("dd").Class("media-link"), "/sites/" + site.Id.ToString("D")));
        return new El(Tag.Div, [.. parts]).Class("wg-link");
    }

    private Badge State(GlanceSite site)
    {
        if (site.State == "published" && site.CertHanging) return Badge.Wait("sites.widget.cert");
        var (key, kind) = RouteWords.ListState(site.State, site.RouteState, _glance.Automatic);
        return new Badge(key, kind);
    }
}
