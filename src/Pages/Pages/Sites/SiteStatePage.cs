using Base.Core;
using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// One saved state of a site (<c>/sites/{id}/states/{state}</c>): the files it added, changed and removed against the state before it, and "Bring back" (the same post as in the list). A state that the site's list does not hold,
/// or a site of somebody else, is not found.
/// </summary>
[Page("/sites/{id:guid}/states/{state:guid}", PagesHost.Perm.SitesRead)]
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

    public override void Define(PageBody page)
    {
        var root = "/sites/" + _site.Id.ToString("D");
        page.TitleOf(_site.Name).Back(root + "/states").Layout("narrow stack");
        var parts = new List<IComponent>
        {
            new El(Tag.P, new Moment(_change.At)),
            new El(Tag.P, new StateWords.Summary(_change.Via, _change.Added.Count, _change.Changed.Count, _change.Removed.Count)).Class("muted"),
        };
        Group(parts, "states.files_added", _change.Added);
        Group(parts, "states.files_changed", _change.Changed);
        Group(parts, "states.files_removed", _change.Removed);
        if (_newest) parts.Add(new El(Tag.P, new Badge(_site.State == "published" ? "states.now_online" : "states.now", "accent")));
        else if (_canWrite)
            parts.Add(new El(Tag.Div, new PostButton(root + "/states", "states.restore") { Kind = ButtonKind.Primary, Mini = false, IconName = Ic.Refresh, Fields = [("state", _change.Id.ToString("D"))] }).Class("cluster"));
        page.Add(new Card("states.change_title", [.. parts]));
    }

    private static void Group(List<IComponent> parts, string titleKey, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        parts.Add(new El(Tag.H3, new T(titleKey)));
        parts.Add(new RowList(paths.Take(Shown).Select(p => (IComponent)new ListRow(new Lead(Ic.Folder), new Text(p), null))));
        if (paths.Count > Shown) parts.Add(new Muted(new Counted("states.more", paths.Count - Shown)));
    }
}
