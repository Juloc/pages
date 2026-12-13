using Base.Core;
using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// The sites of the person (<c>/</c>): name, state, route, files and size, one bounded page by name (LIST-01). The name leads to the site. "New site" stands in the action bar (on a phone the pill's "+"), except where the empty state
/// already offers it as the first step.
/// </summary>
[Page("/", PagesHost.Perm.SitesRead)]
public sealed class SitesPage(ReadSites read) : Page
{
    private Page<Site> _list = new([], null);
    private bool _canWrite;

    private static readonly Column<Site>[] Columns =
    [
        new("sites.col.name", static (ref Html h, Site s) => h.Text(s.Name)) { Link = static (ref Html h, Site s) => h.SetUrl(Attr.Href, "/sites/", s.Id), Wrap = true },
        new("sites.col.state", static (ref Html h, Site s) => Badge.Write(ref h, RouteWords.PublishedKey(s), RouteWords.PublishedKind(s))),
        new("sites.col.route", static (ref Html h, Site s) => Badge.Write(ref h, RouteWords.ChipKey(s.RouteState), RouteWords.ChipKind(s.RouteState))) { From = ColumnFrom.M },
        new("sites.col.files", static (ref Html h, Site s) => h.Plural("sites.files_count", s.Files)) { From = ColumnFrom.M, End = true },
        new("sites.col.size", static (ref Html h, Site s) => h.Bytes(s.Bytes)) { From = ColumnFrom.M, End = true },
    ];

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows(PagesHost.Perm.SitesWrite);
        var result = await c.Run(read, new SitesQuery(c.Query("after"), ReadSites.PageSize));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _list = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("sites.title").Sub("sites.sub");
        var firstStep = _list.Items.Count == 0 && _canWrite;
        page.Add(new Table<Site>(_list.Items, Columns, "sites.empty.title")
        {
            LabelKey = "sites.title",
            Empty = new EmptyState(Ic.Globe, "sites.empty.title", "sites.empty.text", _canWrite ? "/sites/new" : null, "sites.new"),
        });
        page.Add(new Pager(_list.Next is { } next ? "/?after=" + next : null));
        if (_canWrite && !firstStep) page.Add(new ActionBar(null, null, new LinkButton("/sites/new", "sites.new", ButtonKind.Primary) { IconName = Ic.Plus }));
    }
}
