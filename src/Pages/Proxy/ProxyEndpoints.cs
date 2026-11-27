using Base.Accounts;
using Base.Core;
using Base.Web;
using Base.Web.Auth;

namespace Pages.Proxy;

/// <summary>What the browser sees of the proxy settings: never the key, only that there is one and its visible id.</summary>
public sealed record ProxySettingsDto(string? Url, bool Enabled, bool KeySet, string? KeyId, string? Trouble, DateTimeOffset? LastGood);
public sealed record ProxySettingsRequest(string? Url, bool? Enabled, string? Key);
public sealed record ProxyTestDto(string Label, string Mode, string[] Domains, string[] Patterns, bool AnyName, int Max, int Used, int NewNamesPerDay, bool Enabled);

/// <summary>The settings of the proxy app and the "Test" button. Administrator only (SEC-03).</summary>
internal static class ProxyEndpoints
{
    public static void MapProxy(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/pages-proxy").RequireRole("admin");

        admin.MapGet("", async (ProxySettingsStore settings, ProxyStatus status, TimeProvider clock, CancellationToken ct) => Dto(await settings.GetAsync(ct), status, clock));

        admin.MapPut("", async (ProxySettingsRequest body, HttpContext ctx, ProxySettingsStore settings, ProxyStatus status, RouteSignal signal, AuditStore audit, TimeProvider clock) =>
        {
            var current = await settings.GetAsync(ctx.RequestAborted);
            var v = new Validator();
            string? url = null;
            if (!string.IsNullOrWhiteSpace(body.Url) && (url = ProxyUrl.Normalize(body.Url)) is null) v.Fail("url", Validator.NotValid);
            string? key = null;
            if (!string.IsNullOrEmpty(body.Key) && !ProxyKeys.IsValid(key = body.Key.Trim())) v.Fail("key", Validator.NotValid);
            if (v.Error is { } error) return error.ToHttp();
            var enabled = body.Enabled ?? false;
            if (enabled && (url is null || (key is null && current.Key is null))) return Error.Invalid("proxy.incomplete", "The address and the key are needed before it can be switched on.").ToHttp();
            await settings.SaveAsync(url, key, enabled, ctx.RequestAborted);
            signal.ConfigChanged();
            // the key itself is never written anywhere: only that it was changed
            await audit.AddAsync(ctx.Person().UserName, "pages.proxy", ClientAddress.Key(ctx.Connection.RemoteIpAddress), $"enabled={enabled}; address={(url is null ? "none" : "set")}; key={(key is not null ? "changed" : "kept")}", ctx.RequestAborted);
            return Results.Ok(Dto(await settings.GetAsync(ctx.RequestAborted), status, clock));
        });

        // "Test connection": the public part of the grant, with the saved address and key. Not a 401 for a wrong key (the browser would read it as a lost session).
        admin.MapPost("/test", async (HttpContext ctx, IProxyClient client, ProxySettingsStore settings, ProxyStatus status, RouteSignal signal) =>
        {
            if (!(await settings.GetAsync(ctx.RequestAborted)).Complete) return Error.Invalid("proxy.not_configured", "Enter the address and the key first.").ToHttp();
            var reply = await client.GrantAsync(ctx.RequestAborted);
            switch (reply.Outcome)
            {
                case ProxyOutcome.Ok:
                    status.Reset();
                    signal.ConfigChanged();
                    var g = reply.Value!;
                    return Results.Ok(new ProxyTestDto(g.Label, g.Mode, g.Domains, g.Patterns, g.AnyName, g.Max, g.Used, g.NewNamesPerDay, g.Enabled));
                case ProxyOutcome.Unauthorized: return Error.Conflict("proxy.key_refused", "The proxy refused the key.").ToHttp();
                case ProxyOutcome.RateLimited: return Error.Conflict("proxy.busy", "The proxy is busy.").ToHttp();
                case ProxyOutcome.Invalid: return Error.Invalid("proxy.not_valid", "The proxy did not accept the request.").ToHttp();
                default: return Error.Conflict("proxy.unreachable", "The proxy cannot be reached.").ToHttp();
            }
        });
    }

    private static ProxySettingsDto Dto(ProxyConfig c, ProxyStatus status, TimeProvider clock)
    {
        var s = status.Read(clock.GetUtcNow());
        return new ProxySettingsDto(c.Url, c.Enabled, c.Key is not null, c.KeyId, c.Active ? s.Trouble : null, s.LastGood);
    }
}
