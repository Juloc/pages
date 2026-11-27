using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Web;
using Base.Web.Settings;
using Pages.Proxy;
using Pages.Serving;
using Pages.Sites;

// The health check of the container: dotnet Pages.dll health
if (await BaseApp.RunCommandAsync(args) is { } exitCode) return exitCode;

var builder = WebApplication.CreateSlimBuilder(args);
// The two ports are bound here, in code, not by an environment variable: the app only on 8080, the sites only on 8081 (anything else is answered 404).
builder.WebHost.ConfigureKestrel(o => { o.ListenAnyIP(SiteServer.AppPort); o.ListenAnyIP(SiteServer.Port); });
// The one place where the app says what it is (read by /api/about, the sign-in pages and the people management).
builder.AddBase(new BaseAppOptions("pages", "Pages", typeof(Program).Assembly)
{
    Description = new Localized("Small static websites: a name and a folder of files.", "Kleine statische Websites: ein Name und ein Ordner mit Dateien."),
    Icon = "globe",
    AccentHue = 215,                                  // the same number as --accent-hue in wwwroot/app.css
    Start = "/",
    Roles = [new AppRole("admin", new Localized("Administrator", "Administration"))],
    Migrations = [MigrationSet.FromAssembly(typeof(Program).Assembly, "app")],
    Settings = [SettingRule.TextList(SiteEndpoints.RefusedSetting, SettingScope.Instance, maxItems: 100, maxLength: 40), .. SitesSettings.Rules],
});
// The files of the sites live in the app's data volume (next to the key file), so they are part of its backup.
builder.Services.AddSingleton(new SiteFolders(Path.Combine(builder.Configuration["BASE_DATA"] ?? "data", "sites")));
// the client of the proxy app (milestone 3): settings, the HTTP client, the stand-in-able interface, and the one background job
builder.Services.AddSingleton<ProxySettingsStore>();
builder.Services.AddSingleton<IProxyConfigSource>(sp => sp.GetRequiredService<ProxySettingsStore>());
builder.Services.AddSingleton<RouteStore>();
builder.Services.AddSingleton<IRouteStore>(sp => sp.GetRequiredService<RouteStore>());
builder.Services.AddSingleton<ProxyStatus>();
builder.Services.AddSingleton<RouteSignal>();
builder.Services.AddSingleton<IProxyClient>(sp => new HttpProxyClient(
    new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(5) }) { Timeout = Timeout.InfiniteTimeSpan },
    sp.GetRequiredService<IProxyConfigSource>(), sp.GetRequiredService<ILogger<HttpProxyClient>>()));
builder.Services.AddSingleton<RouteEngine>();
builder.Services.AddHostedService<RouteJob>();
builder.Services.AddSingleton<SiteStore>();
builder.Services.AddSingleton<SiteFileStore>();
builder.Services.AddSingleton(sp => SitesDb.Create(sp.GetRequiredService<IConfiguration>()["BASE_DB"] ?? throw new InvalidOperationException("BASE_DB is missing."), sp.GetRequiredService<IConfiguration>()["BASE_DB_PASSWORD_FILE"]));
builder.Services.AddSingleton<SitesLimiter>();
builder.Services.AddSingleton<HubFraming>();
builder.Services.AddSingleton<SiteDirectory>();
builder.Services.AddSingleton<ISiteDirectory>(sp => sp.GetRequiredService<SiteDirectory>());
builder.Services.AddSingleton<IPreviewStore>(sp => new PreviewStore(sp.GetRequiredService<SitesDb>(), TimeProvider.System));
builder.Services.AddSingleton<Previews>();
builder.Services.AddSingleton(sp => new SiteServer(sp.GetRequiredService<ISiteDirectory>(), sp.GetRequiredService<SiteFolders>(), sp.GetRequiredService<Previews>(), sp.GetRequiredService<ILogger<SiteServer>>(), sp.GetRequiredService<SitesLimiter>()));

var app = builder.Build();
await app.StartBaseAsync();
await SiteRepair.RunAsync(app.Services.GetRequiredService<Npgsql.NpgsqlDataSource>(), app.Services.GetRequiredService<SiteFolders>(), app.Logger);
// The split by port comes first, before any middleware of the base: what arrives on the sites port never meets the app's pipeline, whatever its
// Host header or path says. Only the app port is the app; a port that is neither is answered 404 (the split never fails open).
app.MapWhen(ctx => SiteServer.BranchOf(ctx) == SiteServer.Branch.Sites, sites => sites.Run(app.Services.GetRequiredService<SiteServer>().HandleAsync));
app.MapWhen(ctx => SiteServer.BranchOf(ctx) == SiteServer.Branch.Nothing, other => other.Run(ctx => { ctx.Response.StatusCode = StatusCodes.Status404NotFound; return Task.CompletedTask; }));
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
// The hub may frame the app (only while a hub is connected, and only on this port: the sites branch ended above).
app.Use((ctx, next) => app.Services.GetRequiredService<HubFraming>().InvokeAsync(ctx, () => next(ctx)));
// Routing is written down here, after the two branches above and before the base: an endpoint that answers by itself cannot run on the sites port.
app.UseRouting();
app.UseBase();
app.MapBase();
app.MapSites();
app.MapProxy();
app.Run();
return 0;

public partial class Program;
