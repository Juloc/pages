using Base.Core;
using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// The sites of the person (<c>/</c>) as tiles (<see cref="SiteTile"/>), one bounded page by name (LIST-01). "New site" stands in the action bar (on a phone the pill's "+"), except where the empty state
/// already offers it as the first step.
/// </summary>
[Page("/", PagesHost.Perm.SitesRead)]
[Budget(Calls = 1, Trips = 5)]     // ReadSites also asks the proxy settings (an old store with its own connection, fconns) to tell whether the proxy app is set up, see docs/DECISIONS.md
public sealed class SitesPage(ReadSites read) : Page
{
    private Page<Site> _list = new([], null);
    private bool _canWrite;

    private bool _automatic, _deleted;

    private string? _domain;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows(PagesHost.Perm.SitesWrite);
        var result = await c.Run(read, new SitesQuery(c.Query("after"), ReadSites.PageSize));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        (_list, _automatic, _deleted, _domain) = (result.Value.Page, result.Value.Automatic, result.Value.HasDeleted, result.Value.Domain);
    }

    public override void Define(PageBody page)
    {
        page.Title("sites.title").Sub("sites.sub");
        var firstStep = _list.Items.Count == 0 && _canWrite;
        // one column on a phone, two on a wide screen (base has no grid that takes as many tiles as fit)
        if (_list.Items.Count > 0) page.Add(new WidgetGrid([.. _list.Items.Select(site => (1, (IComponent)new SiteTile(site, _automatic, _domain)))]));
        else page.Add(new EmptyState(Ic.Globe, "sites.empty.title", "sites.empty.text", _canWrite ? "/sites/new" : null, "sites.new"));
        page.Add(new Pager(_list.Next is { } next ? "/?after=" + next : null));
        if (_deleted && _canWrite) page.Add(new El(Tag.Div, new LinkButton("/deleted", "sites.deleted.link", ButtonKind.Quiet) { IconName = Ic.Trash }).Class("cluster"));
        if (_canWrite && !firstStep) page.Add(new ActionBar(null, null, new LinkButton("/sites/new", "sites.new", ButtonKind.Primary) { IconName = Ic.Plus }));
    }
}
