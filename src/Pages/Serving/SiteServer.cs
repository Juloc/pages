using System.Net;
using Microsoft.Net.Http.Headers;
using Pages.Sites;

namespace Pages.Serving;

/// <summary>
/// The sites port: its own small pipeline that answers for published sites by the host name and for nothing else. It knows nothing of sessions, the
/// API or the app's pages, sets and reads no cookie (the preview host is the one exception, see <see cref="Previews"/>), and answers a draft, an unknown
/// name and a foreign host with the same page. The split from the app is made by the local port of the connection, first in the pipeline (<see cref="IsSitesRequest"/>).
/// </summary>
public sealed class SiteServer(ISiteDirectory directory, SiteFolders folders, Previews? previews = null)
{
    /// <summary>The port the sites are served on (the app has its own).</summary>
    public const int Port = 8081;

    public static bool IsSitesRequest(HttpContext ctx, int port = Port) => ctx.Connection.LocalPort == port;

    private const string DefaultPage =
        "<!doctype html><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>Not found</title>" +
        "<body style=\"font:1.1rem system-ui,sans-serif;display:grid;place-items:center;min-height:100vh;margin:0\"><p>Nothing here.</p>";

    /// <summary>The content policy of a site: its own files and inline code; with the switch also other servers over https. Never framed, never a form to elsewhere.</summary>
    public static string Csp(bool external) =>
        $"default-src 'self' 'unsafe-inline' data:{(external ? " https:" : "")}; object-src 'none'; base-uri 'self'; frame-ancestors 'none'; form-action 'none'";

    public static void SetHeaders(HttpContext ctx, bool external)
    {
        var h = ctx.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["Referrer-Policy"] = "no-referrer";
        h["X-Frame-Options"] = "DENY";
        h["Content-Security-Policy"] = Csp(external);
        h["Cross-Origin-Resource-Policy"] = "same-origin";
        h["Permissions-Policy"] = "";
        h["Cache-Control"] = "no-cache";
        // on the preview host nothing is kept and nothing is indexed
        if (ctx.Items.ContainsKey(Previews.ItemKey)) { h.CacheControl = "no-store"; h["X-Robots-Tag"] = "noindex, nofollow"; }
    }

    public async Task HandleAsync(HttpContext ctx)
    {
        try
        {
            var ct = ctx.RequestAborted;
            if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method))
            {
                SetHeaders(ctx, false);
                ctx.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                ctx.Response.Headers.Allow = "GET, HEAD";
                return;
            }
            var host = ctx.Request.Host.Value?.ToLowerInvariant() ?? "";
            if (previews is not null && await directory.PreviewHostAsync(ct) is { } previewHost && host == previewHost)
            {
                await previews.HandleAsync(ctx, ServeAsync);
                return;
            }
            var site = await directory.FindPublishedAsync(host, ct);
            if (site is null) { await NotFoundAsync(ctx); return; }
            await ServeAsync(ctx, site);
        }
        catch (OperationCanceledException) { /* the visitor left */ }
        catch (Exception)
        {
            if (!ctx.Response.HasStarted) { SetHeaders(ctx, false); ctx.Response.StatusCode = StatusCodes.Status500InternalServerError; }
        }
    }

    /// <summary>The same answer for a draft, an unknown name and a foreign host: nobody learns which sites exist.</summary>
    public static async Task NotFoundAsync(HttpContext ctx)
    {
        SetHeaders(ctx, false);
        ctx.Response.StatusCode = StatusCodes.Status404NotFound;
        ctx.Response.ContentType = "text/html; charset=utf-8";
        if (!HttpMethods.IsHead(ctx.Request.Method)) await ctx.Response.WriteAsync(DefaultPage);
    }

    /// <summary>The file of the site for the path of the request: a folder gives its <c>index.html</c>, no listing, no dot-files, nothing outside the folder.</summary>
    public async Task ServeAsync(HttpContext ctx, ServedSite site)
    {
        var ct = ctx.RequestAborted;
        var raw = ctx.Request.Path.Value ?? "/";
        var wanted = raw.EndsWith('/') ? raw + "index.html" : raw;
        var path = wanted.StartsWith('/') ? SitePaths.Normalize(wanted[1..]) : null;       // exactly one leading slash: "//x" is not "/x"
        if (path is null) { await NotFoundAsync(ctx); return; }

        var facts = await directory.FindFileAsync(site.Id, path, ct);
        if (facts is null)
        {
            // "/docs" for the folder docs: go to "/docs/", so that relative links in its index.html work
            if (!raw.EndsWith('/') && await directory.FindFileAsync(site.Id, path + "/index.html", ct) is not null)
            {
                SetHeaders(ctx, site.External);
                ctx.Response.StatusCode = StatusCodes.Status301MovedPermanently;
                ctx.Response.Headers.Location = ctx.Request.PathBase + raw + "/" + ctx.Request.QueryString;
                return;
            }
            await NotFoundAsync(ctx);
            return;
        }
        var full = SitePaths.Resolve(folders.Of(site.Id), path);
        if (full is null || !File.Exists(full)) { await NotFoundAsync(ctx); return; }

        SetHeaders(ctx, site.External);
        // a type that is not on the list is a download, never shown
        if (facts.Type == ContentTypes.Fallback) ctx.Response.Headers.ContentDisposition = "attachment";
        var etag = new EntityTagHeaderValue("\"" + Convert.ToHexString(facts.Sha256)[..32] + "\"");
        await Results.File(full, facts.Type, enableRangeProcessing: true, entityTag: etag).ExecuteAsync(ctx);
    }
}
