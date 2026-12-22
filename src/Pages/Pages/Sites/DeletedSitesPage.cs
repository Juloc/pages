using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// The deleted sites (<c>/deleted</c>, linked under the list only when there are some): name, the days they are still kept and "Restore" (<see cref="DeletedSiteRestorePage"/>). A restored site is a draft again.
/// <c>?taken=1</c> says that the last restore found its name in use.
/// </summary>
[Page("/deleted", PagesHost.Perm.SitesWrite)]
public sealed class DeletedSitesPage(ReadDeletedSites read) : Page
{
    private IReadOnlyList<DeletedSite> _sites = [];
    private bool _taken;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _sites = result.Value;
        _taken = c.Query("taken") == "1";
    }

    public override void Define(PageBody page)
    {
        page.Title("sites.deleted.title").Back("/").Layout("narrow stack");
        if (_taken) page.Add(new Notice("warn", new T("sites.deleted.name_taken")));
        if (_sites.Count == 0)
        {
            page.Add(new EmptyState(Ic.Trash, "sites.deleted.empty.title", "sites.deleted.empty.text"));
            return;
        }
        page.Add(new Card(null, new RowList(_sites.Select(s => (IComponent)new ListRow(new Lead(Ic.Trash), new Text(s.Name), new Counted("sites.deleted.days", s.DaysLeft),
            new El(Tag.Span, new PostButton($"/deleted/{s.Id:D}/restore", "sites.deleted.restore") { Kind = ButtonKind.Outline, IconName = Ic.Refresh }).Class("row-end"))))));
    }
}
