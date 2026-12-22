using Base.Core;
using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// One saved state of a site (<c>/sites/{id}/states/{state}</c>): the files it added, changed and removed against the state before it, and "Bring back" (the same post as in the list). A state that the site's list does not hold,
/// or a site of somebody else, is not found.
/// </summary>
[Page("/sites/{id:guid}/states/{state:guid}", PagesHost.Perm.SitesRead)]
[Budget(Calls = 3, Trips = 9)]     // the states and their files are asked of the store, which keeps its own connections (fconns), see docs/DECISIONS.md
public sealed class SiteStatePage(ReadSiteRow readSite, ReadSiteVersions readStates, ReadSiteChange readChange) : Page
{
    /// <summary>How many paths one group shows; a state of a large site can hold thousands.</summary>
    private const int Shown = 200;

    private Site _site = default!;
    private SiteChange _change = default!;
    private bool _newest, _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows(PagesHost.Perm.SitesWrite);
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var state = c.RouteGuid("state") ?? Guid.Empty;
        var site = await c.Run(readSite, id);
        if (!site.Ok) { c.Fail(site.Error!); return; }
        var states = await c.Run(readStates, id);
        if (!states.Ok) { c.Fail(states.Error!); return; }
        // the change service does not know the site of the address: the state has to stand in this site's list
        if (states.Value.All(s => s.Id != state)) { c.Fail(Error.NotFound()); return; }
        var change = await c.Run(readChange, state);
        if (!change.Ok) { c.Fail(change.Error!); return; }
        (_site, _change, _newest) = (site.Value, change.Value, states.Value[0].Id == state);
    }

    /// <summary>Base's item parts, as on the tabs of the site: they give the page the same width and the spaces between the head, the files and the button.</summary>
    public override void Define(PageBody page)
    {
        var root = "/sites/" + _site.Id.ToString("D");
        page.TitleOf(_site.Name).Back(root + "/states").Layout("narrow stack");
        var groups = new List<IComponent>();
        Group(groups, "states.files_added", _change.Added);
        Group(groups, "states.files_changed", _change.Changed);
        Group(groups, "states.files_removed", _change.Removed);
        var parts = new List<IComponent> { new RowList(groups) { Variant = ListVariant.Group } };
        var more = new[] { _change.Added, _change.Changed, _change.Removed }.Sum(g => Math.Max(0, g.Count - Shown));
        if (more > 0) parts.Add(new Muted(new Counted("states.more", more)));
        page.Add(new ItemBody(new ItemSpec
        {
            BackHref = root + "/states",
            Head = new ItemHead
            {
                Lead = new Lead(Ic.Clock),
                Name = new Moment(_change.At),
                Sub = new StateWords.Summary(_change.Via, _change.Added.Count, _change.Changed.Count, _change.Removed.Count),
                End = _newest ? new Badge(_site.State == "published" ? "states.now_online" : "states.now", _site.State == "published" ? "ok" : "info") : null,
            },
            Sections = [ItemSection.Plain(new T("states.change_title"), new Card(null, [.. parts]))],
            Actions = !_newest && _canWrite ? [ItemAction.Post(root + "/states", "states.restore", Ic.Refresh, ButtonKind.Primary, ("state", _change.Id.ToString("D")))] : [],
        }));
    }

    private static void Group(List<IComponent> groups, string titleKey, IReadOnlyList<string> paths)
    {
        if (paths.Count > 0) groups.Add(new RowGroup(titleKey, [.. paths.Take(Shown).Select(p => new ListRow(null, new Text(p), null))]));
    }
}
