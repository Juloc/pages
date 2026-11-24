using Base.Core;
using Base.Web;
using Base.Web.Auth;
using Base.Web.Settings;

namespace Pages.Sites;

public sealed record SiteRequest(string? Name, bool? External);
public sealed record MoveRequest(string? From, string? To);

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

        // the files of a site; the site must be the person's own (DATA-03)
        sites.MapGet("{id:guid}/files", async (Guid id, HttpContext ctx, SiteStore store, SiteFileStore files) =>
            await store.FindAsync(ctx.Person().UserId, id, ctx.RequestAborted) is null ? Error.NotFound().ToHttp() : Results.Ok(await files.ListAsync(id, ctx.RequestAborted)));

        // Read as a download, never as a page: a file of a site must not run on the origin of the app.
        sites.MapGet("{id:guid}/files/{**path}", async (Guid id, string path, HttpContext ctx, SiteStore store, SiteFileStore files) =>
        {
            if (SitePaths.Normalize(path) is not { } clean) return PathInvalid;
            if (await store.FindAsync(ctx.Person().UserId, id, ctx.RequestAborted) is null) return Error.NotFound().ToHttp();
            if (await files.OpenAsync(id, clean, ctx.RequestAborted) is not { } open) return Error.NotFound().ToHttp();
            ctx.Response.Headers.ContentDisposition = "attachment";
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(open.FullPath, "application/octet-stream");
        });

        sites.MapPut("{id:guid}/files/{**path}", async (Guid id, string path, HttpContext ctx, SiteStore store, SiteFileStore files) =>
        {
            if (SitePaths.Normalize(path) is not { } clean) return PathInvalid;
            if (await store.FindAsync(ctx.Person().UserId, id, ctx.RequestAborted) is null) return Error.NotFound().ToHttp();
            var written = await files.WriteAsync(id, clean, ctx.Request.Body, ctx.Request.ContentLength, ctx.RequestAborted);
            return written.Match(Results.Ok, e => e.ToHttp());
        }).WithMaxBody(SiteLimits.MaxFile);

        sites.MapDelete("{id:guid}/files/{**path}", async (Guid id, string path, HttpContext ctx, SiteStore store, SiteFileStore files) =>
        {
            if (SitePaths.Normalize(path) is not { } clean) return PathInvalid;
            if (await store.FindAsync(ctx.Person().UserId, id, ctx.RequestAborted) is null) return Error.NotFound().ToHttp();
            return await files.DeleteAsync(id, clean, ctx.RequestAborted) ? Results.NoContent() : Error.NotFound().ToHttp();
        });

        sites.MapPost("{id:guid}/move", async (Guid id, MoveRequest body, HttpContext ctx, SiteStore store, SiteFileStore files) =>
        {
            if (SitePaths.Normalize(body.From) is not { } from || SitePaths.Normalize(body.To) is not { } to) return PathInvalid;
            if (await store.FindAsync(ctx.Person().UserId, id, ctx.RequestAborted) is null) return Error.NotFound().ToHttp();
            var moved = await files.MoveAsync(id, from, to, ctx.RequestAborted);
            return moved.Ok ? Results.NoContent() : moved.Error!.ToHttp();
        });
    }

    private static IResult PathInvalid => Error.Invalid("path_invalid", "The path is not allowed.").ToHttp();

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
