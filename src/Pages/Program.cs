using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Web;
using Base.Web.Settings;
using Pages.Serving;
using Pages.Sites;

// The health check of the container: dotnet Pages.dll health
if (await BaseApp.RunCommandAsync(args) is { } exitCode) return exitCode;

var builder = WebApplication.CreateSlimBuilder(args);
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
builder.Services.AddSingleton<SiteStore>();
builder.Services.AddSingleton<SiteFileStore>();
builder.Services.AddSingleton<SiteDirectory>();
builder.Services.AddSingleton<ISiteDirectory>(sp => sp.GetRequiredService<SiteDirectory>());
builder.Services.AddSingleton<IPreviewStore>(sp => new PreviewStore(sp.GetRequiredService<Npgsql.NpgsqlDataSource>(), TimeProvider.System));
builder.Services.AddSingleton<Previews>();
builder.Services.AddSingleton<SiteServer>();

var app = builder.Build();
await app.StartBaseAsync();
// The split by port comes first, before any middleware of the base: what arrives on the sites port never meets the app's pipeline,
// whatever its Host header or path says. Sites are only served there; the app is only served on its own port.
app.MapWhen(ctx => SiteServer.IsSitesRequest(ctx), sites => sites.Run(app.Services.GetRequiredService<SiteServer>().HandleAsync));
app.UseBase();
app.MapBase();
app.MapSites();
app.Run();
return 0;

public partial class Program;
