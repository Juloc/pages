using Base.Core;
using System.Text.Json;
using Base.Web.Settings;

namespace Pages.Sites;

/// <summary>The settings of the sites (domain, preview host, sites target) and the names a site may not take, read from the instance settings. Pure reads of the settings table; the checks are the services'.</summary>
public sealed class PagesSettingsStore(SettingsStore settings)
{
    /// <summary>The error of a refused name: the field "name" with its code (I18N-02).</summary>
    public static Error NameError(string code) { var v = new Validator(); v.Fail("name", code == Validator.NotValid ? "name_invalid" : code); return v.Error!; }

    public static string Text(IReadOnlyDictionary<string, string> all, string key) =>
        all.TryGetValue(key, out var json) && JsonSerializer.Deserialize<string>(json) is { } v ? v : "";

    public async Task<PagesSettings> ReadAsync(CancellationToken ct)
    {
        var all = await settings.GetInstanceAsync(ct);
        return new PagesSettings(Text(all, Pages.Serving.SitesSettings.Domain), Text(all, Pages.Serving.SitesSettings.PreviewHost), Text(all, Pages.Serving.SitesSettings.SitesTarget));
    }

    public async Task SaveAsync(string domain, string preview, string target, CancellationToken ct)
    {
        await settings.SetInstanceAsync(Pages.Serving.SitesSettings.Domain, JsonSerializer.Serialize(domain), ct);
        await settings.SetInstanceAsync(Pages.Serving.SitesSettings.PreviewHost, JsonSerializer.Serialize(preview), ct);
        await settings.SetInstanceAsync(Pages.Serving.SitesSettings.SitesTarget, JsonSerializer.Serialize(target), ct);
    }

    /// <summary>Checks a name: the defaults, the setting <c>pages.refusedNames</c> and the label of the preview host are refused (that label can never be a site).</summary>
    public async Task<(string? Name, string? Code)> CheckNameAsync(string? raw, CancellationToken ct)
    {
        var refused = new List<string>(SiteNames.DefaultRefused);
        var all = await settings.GetInstanceAsync(ct);
        if (all.TryGetValue(SiteSettingKeys.RefusedNames, out var json)) refused.AddRange(JsonSerializer.Deserialize<string[]>(json) ?? []);
        if (all.TryGetValue(Pages.Serving.SitesSettings.PreviewHost, out var ph) && Pages.Serving.HostNames.Normalize(JsonSerializer.Deserialize<string>(ph)) is { Length: > 0 } host)
            refused.Add(host.Split('.')[0]);
        var name = SiteNames.Check(raw, refused, out var code);
        return (name, code);
    }
}
