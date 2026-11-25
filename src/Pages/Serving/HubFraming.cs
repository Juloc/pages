using Base.Web;

namespace Pages.Serving;

/// <summary>
/// Lets the hub show the app inside its own window: on the app port, and only while a hub is connected (address, client and secret set, switched on), the
/// answers name the hub's origin as a frame ancestor. Without a hub, or on the sites port, nothing may frame anything (the base's <c>frame-ancestors 'none'</c>
/// and <c>X-Frame-Options: DENY</c> stay). "Open in a new tab" needs none of this.
/// </summary>
public sealed class HubFraming(HubSettingsStore hub)
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(5);
    private sealed record Cached(DateTimeOffset Until, string? Origin);
    private Cached? _cached;

    /// <summary>The origin of the connected hub, or null.</summary>
    public async Task<string?> OriginAsync(CancellationToken ct)
    {
        if (_cached is { } c && c.Until > DateTimeOffset.UtcNow) return c.Origin;
        var config = await hub.GetAsync(ct);
        var origin = config.Active && config.Url is not null && Uri.TryCreate(config.Url, UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Authority) : null;
        _cached = new Cached(DateTimeOffset.UtcNow + Ttl, origin);
        return origin;
    }

    /// <summary>Changes the headers of one answer: the hub's origin next to the app's own in <c>frame-ancestors</c>, no <c>X-Frame-Options</c>.</summary>
    public static void Apply(IHeaderDictionary headers, string origin)
    {
        if (headers.ContentSecurityPolicy.ToString() is { Length: > 0 } csp && csp.Contains("frame-ancestors 'none'", StringComparison.Ordinal))
            headers.ContentSecurityPolicy = csp.Replace("frame-ancestors 'none'", $"frame-ancestors 'self' {origin}", StringComparison.Ordinal);
        headers.Remove("X-Frame-Options");          // it cannot name an origin, and every current browser follows the policy
    }

    /// <summary>Before the base: the headers are only rewritten when the answer starts, after the base has set its own.</summary>
    public async Task InvokeAsync(HttpContext ctx, Func<Task> next)
    {
        if (await OriginAsync(ctx.RequestAborted) is { } origin) ctx.Response.OnStarting(() => { Apply(ctx.Response.Headers, origin); return Task.CompletedTask; });
        await next();
    }
}
