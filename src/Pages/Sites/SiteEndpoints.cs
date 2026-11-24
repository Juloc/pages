using Base.Core;
using Base.Web;
using Base.Web.Auth;
using Base.Web.Settings;

namespace Pages.Sites;

public sealed record SiteRequest(string? Name, bool? External);

/// <summary>The API of the sites. Only the administrator (the owner) makes and changes sites (SEC-03).</summary>
internal static class SiteEndpoints
{
    /// <summary>The names refused besides the defaults: the setting <c>pages.refusedNames</c>.</summary>
    public const string RefusedSetting = "pages.refusedNames";

    public static void MapSites(this IEndpointRouteBuilder app)
    {
        var sites = app.MapGroup("/api/sites").RequireRole("admin");

        sites.MapGet("", async (HttpContext ctx, SiteStore store) => await store.ListAsync(ctx.Person().UserId, ctx.RequestAborted));

        sites.MapGet("{id:guid}", async (Guid id, HttpContext ctx, SiteStore store) =>
            await store.FindAsync(ctx.Person().UserId, id, ctx.RequestAborted) is { } site ? Results.Ok(site) : Error.NotFound().ToHttp());

        sites.MapPost("", async (SiteRequest body, HttpContext ctx, SiteStore store, SettingsStore settings) =>
        {
            var v = new Validator();
            var name = await CheckName(v, body.Name, settings, ctx.RequestAborted);
            if (v.Error is { } error) return error.ToHttp();
            var made = await store.CreateAsync(ctx.Person().UserId, name, ctx.RequestAborted);
            return made.Match(Results.Ok, e => e.ToHttp());
        });

        sites.MapPatch("{id:guid}", async (Guid id, SiteRequest body, HttpContext ctx, SiteStore store, SettingsStore settings) =>
        {
            var v = new Validator();
            string? name = null;
            if (body.Name is not null) name = await CheckName(v, body.Name, settings, ctx.RequestAborted);
            if (v.Error is { } error) return error.ToHttp();
            var changed = await store.UpdateAsync(ctx.Person().UserId, id, name, body.External, ctx.RequestAborted);
            return changed.Match(Results.Ok, e => e.ToHttp());
        });

        sites.MapDelete("{id:guid}", async (Guid id, HttpContext ctx, SiteStore store) =>
            await store.DeleteAsync(ctx.Person().UserId, id, ctx.RequestAborted) ? Results.NoContent() : Error.NotFound().ToHttp());
    }

    private static async Task<string> CheckName(Validator v, string? raw, SettingsStore settings, CancellationToken ct)
    {
        var refused = new List<string>(SiteNames.DefaultRefused);
        if ((await settings.GetInstanceAsync(ct)).TryGetValue(RefusedSetting, out var json))
            refused.AddRange(System.Text.Json.JsonSerializer.Deserialize<string[]>(json) ?? []);
        var name = SiteNames.Check(raw, refused, out var code);
        if (name is null) v.Fail("name", code!);
        return name ?? "";
    }
}
