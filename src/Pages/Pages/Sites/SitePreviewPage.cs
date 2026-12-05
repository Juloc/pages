using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// The preview of a draft: a form with <c>target="_blank"</c> posts here (no script), the service makes a link that works once on the preview host, and the answer is a page that moves on to it. The host comes from the app's own setting, never from the request;
/// <see cref="PageResult.RedirectOut"/> accepts it only over https on the default port (the preview host sits behind the proxy; on a machine of the developer, <c>http</c> only for a loopback name).
/// </summary>
[Page("/sites/{id:guid}/preview", PagesHost.Perm.SitesWrite, MaxBody = 4096, PostOnly = true)]
public sealed class SitePreviewPage(CreatePreviewLink link) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(link, new PreviewAsk(c.RouteGuid("id") ?? Guid.Empty, c.Request.Scheme));
        if (!result.Ok) return PageResult.Fail(result.Error!);
        var to = new Uri(result.Value.Url);
        return PageResult.RedirectOut(to, to.Host);
    }

    public override void Define(PageBody page) => page.Title("sites.preview");
}
