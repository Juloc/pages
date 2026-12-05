using Base.Service;
using Base.Web;
using Microsoft.Net.Http.Headers;

namespace Pages.Sites;

/// <summary>
/// STOPGAP (CODE-07): a file of a site as a download, <c>GET /sites/{id}/download?path=</c>. It belongs in the base: a page that answers a file (or a declared raw door with the guard of a page). The base's pages answer
/// HTML only, and a <c>[ServiceEndpoint]</c> answers JSON, so this endpoint takes the same steps as a page by hand (the session cookie, the permission, the service through the request's scope) and nothing else of the base.
/// The file is never shown as a page of the app: <c>Content-Disposition: attachment</c>, a neutral type, <c>nosniff</c> and <c>no-store</c>, so a file of a site cannot run on the origin of the app (ARCHITECTURE, "Serving").
/// </summary>
internal static class SiteDownload
{
    public static void Map(WebApplication app)
    {
        var appId = app.Services.GetRequiredService<AppId>();
        app.MapGet("/sites/{id:guid}/download", async (HttpContext ctx, Guid id, string? path) =>
        {
            SecurityHeaders.Apply(ctx);
            var request = ctx.Request;
            if (!RequestChecks.FetchSiteOk(request)) { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return; }
            var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
            scope.Enter();
            var caller = await scope.ResolveCallerAsync(request.Cookies[Cookies.SessionName(appId, request.IsHttps)], ctx.RequestAborted);
            if (caller is null) { ctx.Response.Redirect("/"); return; }              // the first page sends a person without a session to the sign-in
            if (!scope.Allows(PagesHost.Perm.SitesRead)) { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return; }
            var result = await scope.Run(ctx.RequestServices.GetRequiredService<ReadSiteFile>(), new SitePath(id, path), ctx.RequestAborted);
            if (!result.Ok) { ctx.Response.StatusCode = result.Error!.Status; return; }
            var open = result.Value;
            var response = ctx.Response;
            response.ContentType = "application/octet-stream";
            response.Headers.CacheControl = "no-store";
            response.Headers["X-Content-Type-Options"] = "nosniff";
            response.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileNameStar = System.IO.Path.GetFileName(open.File.Path) }.ToString();
            response.ContentLength = new FileInfo(open.FullPath).Length;
            await response.SendFileAsync(open.FullPath, ctx.RequestAborted);
        }).ExcludeFromDescription();
    }
}
