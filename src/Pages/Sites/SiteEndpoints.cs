using Base.Accounts;
using Base.Core;
using Base.Web;
using Base.Web.Auth;
using Base.Web.Settings;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

public sealed record SiteRequest(string? Name, bool? External, bool? FallbackIndex = null);
public sealed record PreviewLink(string Url);
public sealed record PagesSettings(string? Domain, string? PreviewHost, string? SitesTarget = null);
public sealed record MoveRequest(string? From, string? To);
/// <summary>
/// The route of a site: its state, its host name (null while no domain is set), the sites port the host has to point to, and whether a preview host is set.
/// SitesTarget: where the route has to point (the setting), or null; then the page names the container port <c>SitesPort</c>.
/// Automatic: the proxy client is configured and on (otherwise the route is made by hand). Want, Reason (a code of the proxy), Since, CheckedAt, CertificateUntil: what the
/// proxy last said. Trouble: <c>key</c>, <c>busy</c> or <c>unreachable</c> while the client has trouble, with BusyUntil and LastGood; PollStopped: nobody is looking actively any more.
/// </summary>
public sealed record RouteInfo(string State, string? Host, int SitesPort, bool PreviewAvailable, string? SitesTarget = null,
    bool Automatic = false, string? Want = null, string? Reason = null, DateTimeOffset? Since = null, DateTimeOffset? CheckedAt = null, DateTimeOffset? CertificateUntil = null,
    string? Trouble = null, DateTimeOffset? BusyUntil = null, DateTimeOffset? LastGood = null, bool PollStopped = false);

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
            var changed = await store.UpdateAsync(ctx.Person().UserId, id, name, body.External, body.FallbackIndex, ctx.RequestAborted);
            return changed.Match(Results.Ok, e => e.ToHttp());
        });

        sites.MapDelete("{id:guid}", async (Guid id, HttpContext ctx, SiteStore store, AuditStore audit) =>
        {
            var site = await store.FindAsync(ctx.Person().UserId, id, ctx.RequestAborted);
            if (site is null || !await store.DeleteAsync(ctx.Person().UserId, id, ctx.RequestAborted)) return Error.NotFound().ToHttp();
            await audit.AddAsync(ctx.Person().UserName, "site.delete", ClientAddress.Key(ctx.Connection.RemoteIpAddress), site.Name, ctx.RequestAborted);
            return Results.NoContent();
        });

        // the two settings of the sites: checked here and written to the audit (the base's own settings route would take them silently)
        var config = app.MapGroup("/api/pages-settings").RequireRole("admin");
        config.MapGet("", async (HttpContext ctx, SettingsStore settings) =>
        {
            var all = await settings.GetInstanceAsync(ctx.RequestAborted);
            return Results.Ok(new PagesSettings(Read(all, SitesSettings.Domain), Read(all, SitesSettings.PreviewHost), Read(all, SitesSettings.SitesTarget)));
        });
        config.MapPut("", async (PagesSettings body, HttpContext ctx, SettingsStore settings, SiteDirectory directory, AuditStore audit) =>
        {
            var v = new Validator();
            var domain = (body.Domain ?? "").Trim().ToLowerInvariant();
            var preview = (body.PreviewHost ?? "").Trim().ToLowerInvariant();
            if (domain.Length > 0 && !SitesSettings.IsHost(domain)) v.Fail("domain", Validator.NotValid);
            if (preview.Length > 0 && !SitesSettings.IsHost(preview)) v.Fail("previewHost", Validator.NotValid);
            var target = (body.SitesTarget ?? "").Trim().ToLowerInvariant();
            if (target.Length > 0 && !SitesSettings.IsHost(target)) v.Fail("sitesTarget", Validator.NotValid);
            if (v.Error is { } error) return error.ToHttp();
            await settings.SetInstanceAsync(SitesSettings.Domain, System.Text.Json.JsonSerializer.Serialize(domain), ctx.RequestAborted);
            await settings.SetInstanceAsync(SitesSettings.PreviewHost, System.Text.Json.JsonSerializer.Serialize(preview), ctx.RequestAborted);
            await settings.SetInstanceAsync(SitesSettings.SitesTarget, System.Text.Json.JsonSerializer.Serialize(target), ctx.RequestAborted);
            directory.Invalidate();
            await audit.AddAsync(ctx.Person().UserName, "pages.settings", ClientAddress.Key(ctx.Connection.RemoteIpAddress), $"domain={domain}; preview={preview}; target={target}", ctx.RequestAborted);
            return Results.NoContent();
        });

        sites.MapPost("{id:guid}/publish", async (Guid id, HttpContext ctx, SiteStore store, AuditStore audit) =>
        {
            if (await store.SetStateAsync(ctx.Person().UserId, id, true, ctx.RequestAborted) is not { } site) return Error.NotFound().ToHttp();
            await audit.AddAsync(ctx.Person().UserName, "site.publish", ClientAddress.Key(ctx.Connection.RemoteIpAddress), site.Name, ctx.RequestAborted);
            return Results.Ok(site);
        });

        sites.MapPost("{id:guid}/unpublish", async (Guid id, HttpContext ctx, SiteStore store, AuditStore audit) =>
        {
            if (await store.SetStateAsync(ctx.Person().UserId, id, false, ctx.RequestAborted) is not { } site) return Error.NotFound().ToHttp();
            await audit.AddAsync(ctx.Person().UserName, "site.unpublish", ClientAddress.Key(ctx.Connection.RemoteIpAddress), site.Name, ctx.RequestAborted);
            return Results.Ok(site);
        });

        // A link to see a draft: a token used once, on the preview host. Without a preview host there is no preview.
        sites.MapPost("{id:guid}/preview", async (Guid id, HttpContext ctx, SiteStore store, SettingsStore settings, IPreviewStore previews) =>
        {
            if (await store.FindAsync(ctx.Person().UserId, id, ctx.RequestAborted) is null) return Error.NotFound().ToHttp();
            var all = await settings.GetInstanceAsync(ctx.RequestAborted);
            if (!all.TryGetValue(SitesSettings.PreviewHost, out var p) || System.Text.Json.JsonSerializer.Deserialize<string>(p) is not { Length: > 0 } host)
                return Error.Conflict("preview_none", "No preview host is set.").ToHttp();
            var token = await previews.CreateLinkAsync(id, ctx.RequestAborted);
            return Results.Ok(new PreviewLink($"{ctx.Request.Scheme}://{host}{Previews.LinkPath}{token}"));
        });

        // the route: what the proxy last said, or (without the client) what the person does by hand: the host name and where it has to point
        sites.MapGet("{id:guid}/route", async (Guid id, HttpContext ctx, SiteStore store, SettingsStore settings, RouteStore routes, ProxySettingsStore proxy, ProxyStatus status, TimeProvider clock) =>
            await RouteOf(id, ctx, store, settings, routes, proxy, status, clock));

        // "Ask again": the owner's button after a refusal (the job never does it by itself), or the first ask of a site published while the client was off
        sites.MapPost("{id:guid}/route/ask", async (Guid id, HttpContext ctx, SiteStore store, SettingsStore settings, RouteStore routes, ProxySettingsStore proxy, ProxyStatus status, TimeProvider clock, RouteSignal signal, AuditStore audit) =>
        {
            if (await store.FindAsync(ctx.Person().UserId, id, ctx.RequestAborted) is not { } site) return Error.NotFound().ToHttp();
            if (!(await proxy.GetAsync(ctx.RequestAborted)).Active) return Error.Conflict("proxy.not_configured", "The proxy is not set up.").ToHttp();
            if (site.State != "published") return Error.Conflict("site.not_published", "The site is not published.").ToHttp();
            await routes.AskAsync(ctx.Person().UserId, id, RouteHosts.Of(site.Name, await routes.DomainAsync(ctx.RequestAborted)), ctx.RequestAborted);
            signal.Wake();
            await audit.AddAsync(ctx.Person().UserName, "site.route.ask", ClientAddress.Key(ctx.Connection.RemoteIpAddress), site.Name, ctx.RequestAborted);
            return await RouteOf(id, ctx, store, settings, routes, proxy, status, clock);
        });

        // "Check now": one more look at the proxy, whatever the schedule says
        sites.MapPost("{id:guid}/route/check", async (Guid id, HttpContext ctx, SiteStore store, RouteSignal signal) =>
        {
            if (await store.FindAsync(ctx.Person().UserId, id, ctx.RequestAborted) is null) return Error.NotFound().ToHttp();
            signal.RequestPoll();
            return Results.NoContent();
        });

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

    private static async Task<IResult> RouteOf(Guid id, HttpContext ctx, SiteStore store, SettingsStore settings, RouteStore routes, ProxySettingsStore proxy, ProxyStatus status, TimeProvider clock)
    {
        if (await store.FindAsync(ctx.Person().UserId, id, ctx.RequestAborted) is not { } site || await routes.InfoAsync(ctx.Person().UserId, id, ctx.RequestAborted) is not { } row) return Error.NotFound().ToHttp();
        var all = await settings.GetInstanceAsync(ctx.RequestAborted);
        var domain = all.TryGetValue(SitesSettings.Domain, out var d) ? System.Text.Json.JsonSerializer.Deserialize<string>(d) : null;
        var preview = all.TryGetValue(SitesSettings.PreviewHost, out var p) ? System.Text.Json.JsonSerializer.Deserialize<string>(p) : null;
        var target = Read(all, SitesSettings.SitesTarget);
        var active = (await proxy.GetAsync(ctx.RequestAborted)).Active;
        var s = status.Read(clock.GetUtcNow());
        return Results.Ok(new RouteInfo(row.State, string.IsNullOrEmpty(domain) ? null : site.Name + "." + domain, SiteServer.Port, !string.IsNullOrEmpty(preview), target.Length > 0 ? target : null,
            active, row.Want, row.Reason, row.Since, row.CheckedAt, row.CertUntil, active ? s.Trouble : null, s.BusyUntil, s.LastGood, active && s.PollStopped));
    }

    private static IResult PathInvalid => Error.Invalid("path_invalid", "The path is not allowed.").ToHttp();

    private static string Read(IReadOnlyDictionary<string, string> all, string key) =>
        all.TryGetValue(key, out var json) && System.Text.Json.JsonSerializer.Deserialize<string>(json) is { } v ? v : "";

    private static async Task<string> CheckName(Validator v, string? raw, SettingsStore settings, CancellationToken ct)
    {
        var refused = new List<string>(SiteNames.DefaultRefused);
        var all = await settings.GetInstanceAsync(ct);
        if (all.TryGetValue(RefusedSetting, out var json)) refused.AddRange(System.Text.Json.JsonSerializer.Deserialize<string[]>(json) ?? []);
        // the label of the preview host (preview.example.com: "preview") can never be a site
        if (all.TryGetValue(SitesSettings.PreviewHost, out var ph) && HostNames.Normalize(System.Text.Json.JsonSerializer.Deserialize<string>(ph)) is { Length: > 0 } host)
            refused.Add(host.Split('.')[0]);
        var name = SiteNames.Check(raw, refused, out var code);
        if (name is null) v.Fail("name", code!);
        return name ?? "";
    }
}
