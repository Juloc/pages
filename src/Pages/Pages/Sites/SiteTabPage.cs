using Base.Core;
using Base.Ui;

namespace Pages.Sites;

/// <summary>The tabs of the page of one site. Each is a page with its own address, so it works without script and a reload shows the same.</summary>
internal enum SiteTab { Files, States, Address }

/// <summary>
/// What the three tabs of one site share (<c>/sites/{id}</c> for the files, <c>/sites/{id}/states</c>, <c>/sites/{id}/address</c>): the site and its route, the head (name, address, state badge), the actions of the page and the tabs.
/// A site of somebody else is not found on every tab (the services name the person, DATA-03).
/// </summary>
public abstract class SiteTabPage(ReadSiteRow readSite, ReadRoute readRoute) : Page
{
    private protected Site Current = default!;
    private protected RouteInfo Route = default!;
    private protected bool CanWrite;

    private protected Guid SiteId(PageContext c) => c.RouteGuid("id") ?? Guid.Empty;

    private protected string Root => "/sites/" + Current.Id.ToString("D");

    /// <summary>The site and its route; false when the request ends here (not found).</summary>
    private protected async ValueTask<bool> LoadSite(PageContext c)
    {
        CanWrite = c.Allows(PagesHost.Perm.SitesWrite);
        var site = await c.Run(readSite, SiteId(c));
        if (!site.Ok) { c.Fail(site.Error!); return false; }
        var route = await c.Run(readRoute, SiteId(c));
        if (!route.Ok) { c.Fail(route.Error!); return false; }
        (Current, Route) = (site.Value, route.Value);
        return true;
    }

    private protected void Frame(PageBody page, SiteTab tab)
    {
        page.TitleOf(Current.Name).Back("/").Layout("narrow stack");
        var (badgeKey, badgeKind) = RouteWords.ListState(Current, Route.Automatic);
        IComponent? address = Current.State == "published" && Route.Host is { } host
            ? new El(Tag.A, new El(Tag.Code, new Text(host))).Set(Attr.Href, SiteAddress.Url(host)).Set(Attr.Target, "_blank").Set(Attr.Rel, "noopener noreferrer")
            : null;
        page.Add(new ItemBody(new ItemSpec
        {
            TitleText = Current.Name,
            BackHref = "/",
            Head = new ItemHead { Lead = new Lead(Ic.Globe, "c"), NameText = Current.Name, Sub = address, End = new Badge(badgeKey, badgeKind) },
        }));
        page.Add(new Tabs("sites.tabs",
            new NavLink(Root, "sites.tab.files", tab == SiteTab.Files, Ic.Folder),
            new NavLink(Root + "/states", "sites.tab.states", tab == SiteTab.States, Ic.Clock),
            new NavLink(Root + "/address", "sites.tab.address", tab == SiteTab.Address, Ic.Globe)));
    }

    /// <summary>The actions of the page in the base's action pill, the same on every tab; <paramref name="main"/> is the tab's own main action. What deletes stands in the menu of the pill.</summary>
    private protected void Actions(PageBody page, IComponent? main = null)
    {
        if (!CanWrite) return;
        var rename = new LinkButton(Root + "/rename", "sites.rename", ButtonKind.Quiet) { IconName = Ic.Edit };
        var delete = new LinkButton(Root + "/delete", "common.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash };
        page.Add(new ActionBar(null, null, main is null ? [rename, delete] : [main, rename, delete]));
    }
}
