using System.Security.Cryptography;
using Base.Data;
using Npgsql;

namespace Pages.Serving;

/// <summary>The tokens of the preview. The link token is used once; it turns into the session token that the cookie carries.</summary>
public interface IPreviewStore
{
    /// <summary>A link token for a draft of the person: valid ten minutes, used once.</summary>
    Task<string> CreateLinkAsync(Guid siteId, CancellationToken ct);
    /// <summary>Uses up a link token and returns the session token for the cookie, or null when it is unknown, used or expired.</summary>
    Task<string?> RedeemLinkAsync(string token, CancellationToken ct);
    /// <summary>The site a session token shows, or null when it is unknown or expired.</summary>
    Task<ServedSite?> FindSessionAsync(string token, CancellationToken ct);
}

public sealed class PreviewStore(SitesDb sitesDb, TimeProvider clock) : IPreviewStore
{
    private NpgsqlDataSource db => sitesDb.Data;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private static byte[] Hash(string token) => SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token));

    /// <summary>256 random bits, url-safe.</summary>
    public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private async Task<string> InsertAsync(Guid siteId, string kind, CancellationToken ct)
    {
        var token = NewToken();
        var now = clock.GetUtcNow();
        await db.ExecAsync("delete from previews where expires_at < $1", ct, now);
        await db.ExecAsync("insert into previews (token_hash, site_id, kind, expires_at) values ($1, $2, $3, $4)", ct, Hash(token), siteId, kind, now + Lifetime);
        return token;
    }

    public Task<string> CreateLinkAsync(Guid siteId, CancellationToken ct) => InsertAsync(siteId, "link", ct);

    public async Task<string?> RedeemLinkAsync(string token, CancellationToken ct)
    {
        // used once: the row is removed in the same statement that reads it
        var site = await db.ScalarAsync<Guid?>("delete from previews where token_hash = $1 and kind = 'link' and expires_at > $2 returning site_id", ct, Hash(token), clock.GetUtcNow());
        return site is { } id ? await InsertAsync(id, "session", ct) : null;
    }

    public Task<ServedSite?> FindSessionAsync(string token, CancellationToken ct) =>
        db.FirstAsync("select s.id, s.name, s.external, s.fallback_index from previews p join sites s on s.id = p.site_id where p.token_hash = $1 and p.kind = 'session' and s.archived_at is null and p.expires_at > $2",
            r => new ServedSite(r.GetGuid(0), r.GetString(1), r.GetBoolean(2), r.GetBoolean(3)), ct, Hash(token), clock.GetUtcNow());
}

/// <summary>
/// The preview host: shows a draft at the root of a host of its own, chosen by a short cookie. This is the one place of the sites port that sets and reads
/// a cookie, and only for this host: a site's own host never looks at a cookie or at <c>/_preview</c>. Without a valid cookie the answer is the default 404.
/// </summary>
public sealed class Previews(IPreviewStore store)
{
    public const string Cookie = "__Host-preview", LinkPath = "/_preview/", ItemKey = "pages.preview";

    public async Task HandleAsync(HttpContext ctx, Func<HttpContext, ServedSite, Task> serve)
    {
        var ct = ctx.RequestAborted;
        // nobody registers a service worker on the preview host: the worker would outlive the cookie and see the next draft
        if (ctx.Request.Headers["Service-Worker"].Count > 0) { await SiteServer.NotFoundAsync(ctx); return; }

        var path = ctx.Request.Path.Value ?? "/";
        if (path.StartsWith(LinkPath, StringComparison.Ordinal))
        {
            // only GET redeems a link: a HEAD from a link scanner must not use it up
            var session = HttpMethods.IsGet(ctx.Request.Method) && path.Length > LinkPath.Length ? await store.RedeemLinkAsync(path[LinkPath.Length..], ct) : null;
            if (session is null) { await SiteServer.NotFoundAsync(ctx); return; }
            ctx.Items[ItemKey] = true;
            ctx.Response.Cookies.Append(Cookie, session, new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, Path = "/", MaxAge = PreviewStore.Lifetime, IsEssential = true });
            // what an earlier draft left in this browser (storage, a worker) goes now; the cookie is not touched
            ctx.Response.Headers["Clear-Site-Data"] = "\"storage\"";
            SiteServer.SetHeaders(ctx, false);
            ctx.Response.StatusCode = StatusCodes.Status302Found;
            ctx.Response.Headers.Location = "/";
            return;
        }
        // the marks (no-store, noindex, no worker) only come with a found session: without one the answer is the default 404, like on any other host
        if (ctx.Request.Cookies[Cookie] is { Length: > 0 } token && await store.FindSessionAsync(token, ct) is { } site)
        {
            ctx.Items[ItemKey] = true;
            await serve(ctx, site);
        }
        else await SiteServer.NotFoundAsync(ctx);
    }
}
