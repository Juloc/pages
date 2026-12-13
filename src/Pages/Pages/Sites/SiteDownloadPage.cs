using Base.Ui;
using Base.Web.Files;

namespace Pages.Sites;

/// <summary>
/// A file of a site as a download (<c>GET /sites/{id}/download?path=</c>), answered with the base's file answer (decision 586): <c>attachment</c>, <c>no-store</c> and <c>nosniff</c> come from the base.
/// The type is always <c>application/octet-stream</c>, so a file of a site is never shown as a page on the origin of the app (ARCHITECTURE, "Serving").
/// </summary>
[Page("/sites/{id:guid}/download", PagesHost.Perm.SitesRead)]
public sealed class SiteDownloadPage(ReadSiteFile read) : Page
{
    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, new SitePath(c.RouteGuid("id") ?? Guid.Empty, c.Query("path")));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        var open = result.Value;
        c.File(FileAnswer.Stream(File.OpenRead(open.FullPath), "application/octet-stream", Path.GetFileName(open.File.Path)));
    }

    public override void Define(PageBody page) { }
}
