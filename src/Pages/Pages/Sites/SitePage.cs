using Base.Core;
using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// One site, the tab "files" (<c>/sites/{id}</c>): a table whose rows open the editor or the download and hold the other actions in one menu, the upload with <see cref="FileDrop"/> for files and for a folder, a new file,
/// and the limits as meters. Publishing and the switches are on <see cref="SiteAddressPage"/>, the saved states on <see cref="SiteStatesPage"/>.
/// Three service calls (the site, its route for the head, its files); the files and the route are <c>Execute</c> services around the old stores, which keep their own connections, so the budget names the trips (docs/DECISIONS.md).
/// </summary>
[Page("/sites/{id:guid}", PagesHost.Perm.SitesRead)]
[Budget(Calls = 3, Trips = 9)]     // ReadSiteFiles and ReadRoute run the stores of 0.x with their own connections (fconns); every store call is one trip
public sealed partial class SitePage(ReadSiteRow readSite, ReadSiteFiles readFiles, ReadRoute readRoute) : SiteTabPage(readSite, readRoute)
{
    /// <summary>How many files one page of the table shows; a site holds at most 2000.</summary>
    public const int FilesPerPage = 40;

    private List<SiteFile> _files = [];
    private string? _next;
    private string _after = "";

    public override async ValueTask Load(PageContext c)
    {
        if (!await LoadSite(c)) return;
        var files = await c.Run(readFiles, SiteId(c));
        if (!files.Ok) { c.Fail(files.Error!); return; }
        // the table shows one page of the list by the path of the last row (the list is the site's own, at most 2000 rows, in the order of the database)
        // sorted here by ordinal compare (the collation of the database is not ours to rely on), and the page starts at the first path after `after`, so a path that is gone still shows the right page (review U-3)
        _after = SiteBack.After(c);
        var all = files.Value.OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
        var start = _after.Length == 0 ? 0 : all.FindIndex(f => string.CompareOrdinal(f.Path, _after) > 0);
        if (start < 0) start = all.Count;
        _files = [.. all.Skip(start).Take(FilesPerPage)];
        _next = start + FilesPerPage < all.Count ? _files[^1].Path : null;
    }

    public override void Define(PageBody page)
    {
        Frame(page, SiteTab.Files);
        page.Add(new Card("app.files.title", FilesBody(Root)));
        if (CanWrite) page.Add(new ActionBar(null, null, new LinkButton(Root + "/new-file", "files.new", ButtonKind.Primary) { IconName = Ic.Plus }));
    }
}
