using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Ui;
using Base.Web;
using Base.Web.Settings;
using Pages.Proxy;
using Pages.Serving;
using Pages.Sites;

namespace Pages;

/// <summary>
/// The app's own part of an app on base 1.x: its definition (id, name, roles with their permissions, migrations, settings) and the four calls of the base. Besides
/// the app's own port the app has the sites port: a second listener branched by the local port BEFORE <c>UseBase</c> (docs/DECISIONS.md, agreed with the base chief).
/// </summary>
public static class PagesHost
{
    public const string AppIdValue = "pages";

    /// <summary>The permissions of the app (SEC-03). The role "admin" holds every permission and names none; the names are here for the pages and services of P1 and P2.</summary>
    public static class Perm
    {
        public const string SitesRead = "sites.read", SitesWrite = "sites.write", SettingsWrite = "settings.write";
    }

    /// <summary>The set name "app" is the one the applied scripts were checksummed under: it never changes (DATA-02).</summary>
    public static MigrationSet Migrations => MigrationSet.FromAssembly(typeof(PagesHost).Assembly, "app");

    public static BaseAppOptions Options => new(AppIdValue, "Pages", typeof(PagesHost).Assembly)
    {
        Migrations = [Migrations],
        Description = new Localized("Small static websites: a name and a folder of files.", "Kleine statische Websites: ein Name und ein Ordner mit Dateien."),
        Icon = "globe",
        AccentHue = 215,                                  // the same number as --accent-hue in Assets/app.css
        AccentColor = "#1f1f1f",                          // the same colour as --accent-color in Assets/app.css (COLOR-01): graphite like Caddy
        Start = "/",
        Places =
        [
            new("/", "nav.sites", "globe", Perm.SitesRead),
            new("/settings", "settings.title", "sliders", Permissions.Session, Foot: true),
        ],
        // the tool door (POST /api/mcp/v1, base access tokens): a replace of all files of a site comes in one request, so the body may be 4 MiB, the most the base allows (docs/DECISIONS.md)
        Tools = new ToolDoorOptions(MaxBodyBytes: 4 * 1024 * 1024),
        Embeddable = true,                                // the connected hub may frame the app (the base writes the frame-ancestors itself)
        Roles = [new AppRole(Roles.Admin, new Localized("Administrator", "Administration"))],
        Settings = [SettingRule.TextList(SiteSettingKeys.RefusedNames, SettingScope.Instance, maxItems: 100, maxLength: 40), .. SitesSettings.Rules],
    };

    /// <summary>Makes the app. <paramref name="configure"/> lets a test change the host (the test server).</summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateSlimBuilder(args);
        // The two ports are bound here, in code: the app on 8080, the sites on 8081 (anything else is answered 404). Only a tool that sets ASPNETCORE_URLS (the walkthrough, dotnet run) gets ports of its own, on the loopback (ListenPorts).
        var ports = ListenPorts.From(builder.Configuration);
        builder.WebHost.ConfigureKestrel(o =>
        {
            if (ports.Loopback) { o.Listen(System.Net.IPAddress.Loopback, ports.App); o.Listen(System.Net.IPAddress.Loopback, ports.Sites); }
            else { o.ListenAnyIP(ports.App); o.ListenAnyIP(ports.Sites); }
        });
        configure?.Invoke(builder);
        builder.AddBase(Options);
        // The files of the sites live in the app's data volume (next to the key file), so they are part of its backup.
        builder.Services.AddSingleton(new SiteFolders(Path.Combine(builder.Configuration["BASE_DATA"] ?? "data", "sites")));
        // the client of the proxy app: settings, the HTTP client (TryAdd: a test registers its stand-in first), and the one background job
        builder.Services.AddSingleton<ProxySettingsStore>();
        builder.Services.AddSingleton<IProxyConfigSource>(sp => sp.GetRequiredService<ProxySettingsStore>());
        builder.Services.AddSingleton<RouteStore>();
        builder.Services.AddSingleton<IRouteStore>(sp => sp.GetRequiredService<RouteStore>());
        builder.Services.AddSingleton<ProxyStatus>();
        builder.Services.AddSingleton<RouteSignal>();
        builder.Services.AddProxyClient();
        builder.Services.AddSingleton<RouteEngine>();
        builder.Services.AddHostedService<RouteJob>();
        builder.Services.AddHostedService<SiteBinWorker>();
        builder.Services.AddSingleton<PagesSettingsStore>();
        builder.Services.AddSingleton<RouteViews>();
        builder.Services.AddSingleton<SiteStore>();
        builder.Services.AddSingleton<SiteVersionStore>();
        builder.Services.AddSingleton<IAccessEnding, PreviewsEnding>();
        builder.Services.AddSingleton<SiteFileStore>();
        builder.Services.AddSingleton<SiteRestorer>();
        // the same default as the base (OPS-02): without BASE_DB the service db of the stack
        builder.Services.AddSingleton(sp => SitesDb.Create(sp.GetRequiredService<IConfiguration>()["BASE_DB"] is { Length: > 0 } given ? given : BaseApp.DefaultConnection, sp.GetRequiredService<IConfiguration>()["BASE_DB_PASSWORD_FILE"]));
        builder.Services.AddSingleton<SitesLimiter>();
        builder.Services.AddSingleton<SiteDirectory>();
        builder.Services.AddSingleton<ISiteDirectory>(sp => sp.GetRequiredService<SiteDirectory>());
        builder.Services.AddSingleton<IPreviewStore>(sp => new PreviewStore(sp.GetRequiredService<SitesDb>(), TimeProvider.System));
        builder.Services.AddSingleton<Previews>();
        builder.Services.AddSingleton(sp => new SiteServer(sp.GetRequiredService<ISiteDirectory>(), sp.GetRequiredService<SiteFolders>(), sp.GetRequiredService<Previews>(), sp.GetRequiredService<ILogger<SiteServer>>(), sp.GetRequiredService<SitesLimiter>()));

        var app = builder.Build();
        // The split by port comes first, before any middleware of the base: what arrives on the sites port never meets the app's pipeline, whatever its
        // Host header or path says. Only the app port is the app; a port that is neither is answered 404 (the split never fails open).
        app.MapWhen(ctx => SiteServer.BranchOf(ctx, ports.App, ports.Sites) == SiteServer.Branch.Sites, sites => sites.Run(app.Services.GetRequiredService<SiteServer>().HandleAsync));
        app.MapWhen(ctx => SiteServer.BranchOf(ctx, ports.App, ports.Sites) == SiteServer.Branch.Nothing, other => other.Run(ctx => { ctx.Response.StatusCode = StatusCodes.Status404NotFound; return Task.CompletedTask; }));
        // The app's own port refuses (421) the host of the preview and the host of a site: those names belong to the sites port, never to the app.
        app.Use(async (ctx, next) =>
        {
            if (await app.Services.GetRequiredService<SiteDirectory>().IsSiteOrPreviewHostAsync(HostNames.Normalize(ctx.Request.Host.Value), ctx.RequestAborted))
            {
                ctx.Response.StatusCode = StatusCodes.Status421MisdirectedRequest;
                return;
            }
            await next(ctx);
        });
        // Routing is written down here, after the two branches above and before the base: an endpoint that answers by itself cannot run on the sites port.
        app.UseRouting();
        app.UseBase();
        app.MapBase();
        // the route state of the site page follows this stream (a LiveRegion); it carries only "ask the region again", never data
        app.MapLiveStream(RouteLive.Stream, Perm.SitesRead, _ => RouteLive.Topic);
        return app;
    }

    /// <summary>Brings the schema up to date, repairs the folders of the sites, then starts.</summary>
    public static async Task StartAsync(WebApplication app)
    {
        await app.StartBaseAsync();
        await ClearLeftoversAsync(app);   // before the repair, which would keep the folder of a deleted person's site in quarantine
        await SiteRepair.RunAsync(app.Services.GetRequiredService<Npgsql.NpgsqlDataSource>(), app.Services.GetRequiredService<SiteFolders>(), app.Services.GetRequiredService<TimeProvider>(), app.Logger);
        // the clean-up of the states: old states of every site, and kept contents no state uses (older than an hour, so a change that is running now is never touched)
        await app.Services.GetRequiredService<SiteVersionStore>().SweepAsync(TimeSpan.FromHours(1));
        // a site went into the bin or came out: the served sites and the proxy job hear it only after the commit
        app.Services.GetRequiredService<WriteNotifier>().Subscribe(done =>
        {
            if (done.Service == typeof(DeleteSite) || done.Service == typeof(RestoreSite)) app.Services.GetRequiredService<SiteStore>().Changed();
            // a person is gone, for good: what their sites left behind goes now (the worker of the bin tries again if this fails)
            if (done.Service == typeof(DeletePerson)) _ = ClearLeftoversAsync(app);
        });
        await app.StartAsync();
    }

    private static async Task ClearLeftoversAsync(WebApplication app)
    {
        try { await app.Services.GetRequiredService<SiteStore>().ClearLeftoversAsync(app.Lifetime.ApplicationStopping); }
        catch (Exception e) { app.Logger.LogWarning("What the sites of a deleted person left behind could not be cleared ({Kind}); it is tried again in an hour.", e.GetType().Name); }
    }
}

public sealed class PagesProgram
{
    public static async Task Main(string[] args)
    {
        var app = PagesHost.Build(args);
        await PagesHost.StartAsync(app);
        await app.WaitForShutdownAsync();
    }
}
