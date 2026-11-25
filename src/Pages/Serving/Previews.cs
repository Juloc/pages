namespace Pages.Serving;

/// <summary>The preview host (milestone 2c): shows a draft at the root, chosen by a short cookie that only this host reads.</summary>
public sealed class Previews
{
    public Task HandleAsync(HttpContext ctx, Func<HttpContext, ServedSite, Task> serve) => SiteServer.NotFoundAsync(ctx);
}
