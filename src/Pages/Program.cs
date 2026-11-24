using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Web;
using Base.Web.Settings;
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
    Settings = [SettingRule.TextList(SiteEndpoints.RefusedSetting, SettingScope.Instance, maxItems: 100, maxLength: 40)],
});
// The files of the sites live in the app's data volume (next to the key file), so they are part of its backup.
builder.Services.AddSingleton(new SiteFolders(Path.Combine(builder.Configuration["BASE_DATA"] ?? "data", "sites")));
builder.Services.AddSingleton<SiteStore>();
builder.Services.AddSingleton<SiteFileStore>();

var app = builder.Build();
await app.StartBaseAsync();
app.UseBase();
app.MapBase();
app.MapSites();
app.Run();
return 0;

public partial class Program;
