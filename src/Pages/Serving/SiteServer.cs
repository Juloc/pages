using Microsoft.Net.Http.Headers;
using Pages.Sites;

namespace Pages.Serving;

/// <summary>
/// The sites port: its own small pipeline that answers for published sites by the host name and for nothing else. It knows nothing of sessions, the
/// API or the app's pages, sets and reads no cookie (the preview host is the one exception, see <see cref="Previews"/>), and answers a draft, an unknown
/// name and a foreign host with the same page. The split from the app is made by the local port of the connection, first in the pipeline (<see cref="Branch"/>).
/// Forwarded headers are not applied here: the host is the <c>Host</c> header as the proxy passes it (it has to pass the original one).
/// </summary>
public sealed class SiteServer(ISiteDirectory directory, SiteFolders folders, Previews? previews = null, ILogger<SiteServer>? log = null, SitesLimiter? limiter = null)
{
    /// <summary>The ports are bound in code (Program.cs), not by the environment: the app is only on <see cref="AppPort"/>, the sites only on <see cref="Port"/>.</summary>
    public const int AppPort = 8080, Port = 8081;

    public enum Branch { App, Sites, Nothing }

    /// <summary>A file with this name in the top folder of a site is the site's own page for unknown addresses.</summary>
    public const string OwnNotFoundFile = "404.html";

    /// <summary>Which pipeline a connection belongs to, by its local port and by nothing else. Any port that is neither is nothing (404), so the split never fails open.</summary>
    public static Branch BranchOf(HttpContext ctx, int appPort = AppPort, int sitesPort = Port) =>
        ctx.Connection.LocalPort == sitesPort ? Branch.Sites : ctx.Connection.LocalPort == appPort ? Branch.App : Branch.Nothing;

    private const string DefaultPage =
        "<!doctype html><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>Not found</title>" +
        "<body style=\"font:1.1rem system-ui,sans-serif;display:grid;place-items:center;min-height:100vh;margin:0\"><p>Nothing here.</p>";

    /// <summary>
    /// The content policy of a site: its own files and inline code, nothing outward. With the switch the lists for pictures, fonts, styles, media and scripts also
    /// take https sources; <c>connect-src</c> and <c>frame-src</c> stay <c>'self'</c> in every case (a script cannot send data anywhere nor ask other hosts).
    /// On the preview host no worker; for a vector picture a sandbox (its script, if any, cannot run).
    /// </summary>
    public static string Csp(bool external, bool preview = false, bool sandbox = false)
    {
        var p = new List<string> { "default-src 'self' 'unsafe-inline' data:" };
        if (external)
            p.AddRange(["img-src 'self' data: https:", "font-src 'self' data: https:", "style-src 'self' 'unsafe-inline' https:", "media-src 'self' data: https:", "script-src 'self' 'unsafe-inline' https:"]);
        p.AddRange(["connect-src 'self'", "frame-src 'self'", "worker-src " + (preview ? "'none'" : "'self'"), "object-src 'none'", "base-uri 'self'", "frame-ancestors 'none'", "form-action 'none'"]);
        if (sandbox) p.Add("sandbox");
        return string.Join("; ", p);
    }

    public static void SetHeaders(HttpContext ctx, bool external, string? contentType = null)
    {
        var preview = ctx.Items.ContainsKey(Previews.ItemKey);
        var h = ctx.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["Referrer-Policy"] = "no-referrer";
        h["X-Frame-Options"] = "DENY";
        h["Content-Security-Policy"] = Csp(external, preview, sandbox: contentType == "image/svg+xml");
        h["Cross-Origin-Resource-Policy"] = "same-origin";
        h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=(), interest-cohort=()";
        h["Cache-Control"] = "no-cache";
        // on the preview host nothing is kept and nothing is indexed
        if (preview) { h.CacheControl = "no-store"; h["X-Robots-Tag"] = "noindex, nofollow"; }
    }

    public async Task HandleAsync(HttpContext ctx)
    {
        if (limiter is not null && !limiter.TryEnter())
        {
            ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            ctx.Response.Headers.RetryAfter = "1";
            return;
        }
        try { await HandleCoreAsync(ctx); }
        catch (OperationCanceledException) { /* the visitor left */ }
        catch (Exception e)
        {
            log?.LogError(e, "The sites port failed on a request");       // the exception only, never the host, path or content of the request
            if (!ctx.Response.HasStarted) { SetHeaders(ctx, false); ctx.Response.StatusCode = StatusCodes.Status500InternalServerError; }
        }
        finally { limiter?.Exit(); }
    }

    private async Task HandleCoreAsync(HttpContext ctx)
    {
        var ct = ctx.RequestAborted;
        if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method))
        {
            SetHeaders(ctx, false);
            ctx.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            ctx.Response.Headers.Allow = "GET, HEAD";
            return;
        }
        var host = HostNames.Normalize(ctx.Request.Host.Value);
        if (previews is not null && await directory.PreviewHostAsync(ct) is { } previewHost && host == previewHost)
        {
            await previews.HandleAsync(ctx, ServeAsync);
            return;
        }
        var site = await directory.FindPublishedAsync(host, ct);
        if (site is null) { await NotFoundAsync(ctx); return; }
        await ServeAsync(ctx, site);
    }

    /// <summary>The same answer for a draft, an unknown name and a foreign host: nobody learns which sites exist.</summary>
    public static async Task NotFoundAsync(HttpContext ctx)
    {
        // the marks of the preview host belong to a found session only; a missing one looks like any other 404
        ctx.Items.Remove(Previews.ItemKey);
        SetHeaders(ctx, false);
        ctx.Response.StatusCode = StatusCodes.Status404NotFound;
        ctx.Response.ContentType = "text/html; charset=utf-8";
        if (!HttpMethods.IsHead(ctx.Request.Method)) await ctx.Response.WriteAsync(DefaultPage);
    }

    /// <summary>
    /// An unknown address of a found site: its own <see cref="OwnNotFoundFile"/> with status 404 and the headers of any of its files, when it has one and a page is asked for; else the default answer.
    /// Written whole, without ETag and ranges: a condition or a range would turn the 404 into another status.
    /// </summary>
    private async Task SiteNotFoundAsync(HttpContext ctx, ServedSite site)
    {
        var ct = ctx.RequestAborted;
        if (WantsPage(ctx.Request) && await directory.FindFileAsync(site.Id, OwnNotFoundFile, ct) is not null
            && SitePaths.ResolveReal(folders.Of(site.Id), OwnNotFoundFile) is { } full && new FileInfo(full) is { Exists: true } file)
        {
            var type = ContentTypes.For(OwnNotFoundFile);
            SetHeaders(ctx, site.External, type);
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
            ctx.Response.ContentType = type;
            ctx.Response.ContentLength = file.Length;
            if (!HttpMethods.IsHead(ctx.Request.Method)) await ctx.Response.SendFileAsync(full, ct);
            return;
        }
        await NotFoundAsync(ctx);
    }

    /// <summary>A browser that opens an address names <c>text/html</c>. A client that takes anything gets the page too, unless the address names a picture, a script or another file.</summary>
    private static bool WantsPage(HttpRequest request)
    {
        var accept = request.Headers.Accept.ToString();
        if (accept.Contains("text/html", StringComparison.OrdinalIgnoreCase)) return true;
        return (accept.Length == 0 || accept.Contains("*/*", StringComparison.Ordinal))
            && Path.GetExtension(request.Path.Value ?? "").ToLowerInvariant() is "" or ".html" or ".htm";
    }

    /// <summary>The file of the site for the path of the request: a folder gives its <c>index.html</c>, no listing, no dot-files, nothing outside the folder, no link.</summary>
    public async Task ServeAsync(HttpContext ctx, ServedSite site)
    {
        var ct = ctx.RequestAborted;
        var raw = ctx.Request.Path.Value ?? "/";
        var wanted = raw.EndsWith('/') ? raw + "index.html" : raw;
        var path = wanted.StartsWith('/') ? SitePaths.Normalize(wanted[1..]) : null;       // exactly one leading slash: "//x" is not "/x"
        if (path is null) { await SiteNotFoundAsync(ctx, site); return; }

        var facts = await directory.FindFileAsync(site.Id, path, ct);
        if (facts is null)
        {
            // "/docs" for the folder docs: go to "/docs/", so that relative links in its index.html work (the path is written encoded)
            if (!raw.EndsWith('/') && await directory.FindFileAsync(site.Id, path + "/index.html", ct) is not null)
            {
                SetHeaders(ctx, site.External);
                ctx.Response.StatusCode = StatusCodes.Status301MovedPermanently;
                ctx.Response.Headers.Location = ctx.Request.PathBase.ToUriComponent() + new PathString(raw).ToUriComponent() + "/" + ctx.Request.QueryString;
                return;
            }
            // a site that handles every address itself: the start page, status 200 (never for a path of the reserved prefix; the root index.html must exist)
            if (site.FallbackIndex && path != "_kit" && !path.StartsWith("_kit/", StringComparison.OrdinalIgnoreCase)
                && await directory.FindFileAsync(site.Id, "index.html", ct) is { } root)
            {
                path = "index.html"; facts = root;
            }
            else { await SiteNotFoundAsync(ctx, site); return; }
        }
        var full = SitePaths.ResolveReal(folders.Of(site.Id), path);
        if (full is null || !File.Exists(full)) { await SiteNotFoundAsync(ctx, site); return; }

        // the type comes from the path as it is now, not from what was stored when the file had another name
        var type = ContentTypes.For(path);
        SetHeaders(ctx, site.External, type);
        // a type that is not on the list is a download, never shown
        if (type == ContentTypes.Fallback) ctx.Response.Headers.ContentDisposition = "attachment";
        var etag = new EntityTagHeaderValue("\"" + Convert.ToHexString(facts.Sha256)[..32] + "\"");
        await Results.File(full, type, enableRangeProcessing: true, entityTag: etag).ExecuteAsync(ctx);
    }
}
