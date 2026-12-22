using Base.Core;
using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// The tab "states" of one site: the saved states, newest first. "Bring back" is an ordinary post to <see cref="RestoreSiteVersion"/> without a question (the files it replaces are kept in a new state), and the answer offers "Undo"
/// (<see cref="SiteStateUndoPage"/>). A state opens to its list of files (<see cref="SiteStatePage"/>).
/// </summary>
[Page("/sites/{id:guid}/states", PagesHost.Perm.SitesRead, MaxBody = 4096)]
[Budget(Calls = 3, Trips = 9)]     // ReadRoute runs the stores of 0.x with their own connections (fconns), see docs/DECISIONS.md
public sealed class SiteStatesPage(ReadSiteRow readSite, ReadRoute readRoute, ReadSiteVersions readStates, RestoreSiteVersion restore) : SiteTabPage(readSite, readRoute)
{
    /// <summary>How many states one page of the list shows.</summary>
    public const int PerPage = 30;

    private List<SiteState> _states = [];
    private Guid _newest;
    private string? _next;

    public override async ValueTask Load(PageContext c)
    {
        if (!await LoadSite(c)) return;
        var states = await c.Run(readStates, SiteId(c));
        if (!states.Ok) { c.Fail(states.Error!); return; }
        var all = states.Value;
        _newest = all.Count > 0 ? all[0].Id : Guid.Empty;
        // the list goes on after the last state of the page before; a state that is gone meanwhile shows the first page again
        var start = 0;
        if (Guid.TryParse(c.Query("after"), out var after))
            for (var i = 0; i < all.Count; i++)
                if (all[i].Id == after) start = i + 1;
        _states = [.. all.Skip(start).Take(PerPage)];
        _next = start + PerPage < all.Count ? _states[^1].Id.ToString("D") : null;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = SiteId(c);
        var back = "/sites/" + id.ToString("D") + "/states";
        if (!Guid.TryParse(form.Get("state"), out var state)) return PageResult.Fail(Error.NotFound());
        var r = await c.Run(restore, new RestoreVersion(id, state));
        if (!r.Ok) return PageResult.From(r.Error!);
        return r.Value.Id is { } made
            ? PageResult.Redirect(back, "hint.state_restored", action: new HintAction(back + "/" + made.ToString("D") + "/undo", "common.undo", Post: true))
            : PageResult.Redirect(back, "hint.state_same");
    }

    public override void Define(PageBody page)
    {
        Frame(page, SiteTab.States);
        Actions(page);
        if (_states.Count == 0)
        {
            page.Add(new EmptyState(Ic.Clock, "states.empty.title", "states.empty.text"));
            return;
        }
        page.Add(new Card("states.title", new RowList(_states.Select(Row)), new Muted(new T("states.kept"))));
        page.Add(new Pager(_next is { } next ? Root + "/states?after=" + next : null));
    }

    private IComponent Row(SiteState s)
    {
        IComponent end = s.Id == _newest
            ? new Badge(Current.State == "published" ? "states.now_online" : "states.now", Current.State == "published" ? "ok" : "info")
            : CanWrite
                ? new El(Tag.Span, new PostButton(Root + "/states", "states.restore") { Kind = ButtonKind.Outline, IconName = Ic.Refresh, Fields = [("state", s.Id.ToString("D"))] }).Class("row-end")     // base's row end: the row stays one line, its text wraps
                : new Text("");
        var title = new El(Tag.A, new Moment(s.At)).Set(Attr.Href, Root + "/states/" + s.Id.ToString("D"));
        return new ListRow(new Lead(Ic.Clock), title, new StateWords.Summary(s.Via, s.Added, s.Changed, s.Removed), end);
    }
}
