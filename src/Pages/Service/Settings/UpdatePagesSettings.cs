using System.Text.Json.Nodes;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;
using Pages.Sites;

namespace Pages.Settings;

/// <summary>
/// Checks and saves the three settings and writes them to the audit (the base's own settings route would take them silently). The served sites forget what they knew. A value that is not given (null: a tool that names only what it changes) stays as it is; an empty one clears it.
/// Dangerous: every published site is reached under another address. The answer holds the values before, which is the way back.
/// </summary>
[Tool]
public sealed class UpdatePagesSettings(PagesSettingsStore store, SiteDirectory directory, AuditStore audit) : Service<PagesSettings, SettingsChange>
{
    public override ServiceInfo Info => new(Op.Write, PagesHost.Perm.SettingsWrite) { Danger = Danger.Dangerous, GoesOut = true };

    private static string Clean(string? v) => (v ?? "").Trim().ToLowerInvariant();

    /// <summary>True when the sites domain is the host the app is reached at, or a parent of it (a site of that name would answer on the app's own host). Empty or unknown host: false.</summary>
    internal static bool Covers(string domain, string? host)
    {
        if (domain.Length == 0 || string.IsNullOrEmpty(host)) return false;
        host = host.ToLowerInvariant();
        return host == domain || host.EndsWith("." + domain, StringComparison.Ordinal);
    }

    private static JsonObject Shown(PagesSettings s) => new() { ["domain"] = s.Domain, ["previewHost"] = s.PreviewHost, ["sitesTarget"] = s.SitesTarget };

    protected override Error? Validate(PagesSettings input)
    {
        var v = new Validator();
        if (Clean(input.Domain) is { Length: > 0 } d && !SitesSettings.IsHost(d)) v.Fail("domain", Validator.NotValid);
        if (Clean(input.PreviewHost) is { Length: > 0 } p && !SitesSettings.IsHost(p)) v.Fail("previewHost", Validator.NotValid);
        // the preview is opened with PageResult.RedirectOut, which takes https on the default port only (or http for a loopback name): a host with a port would end in the error page (P-07)
        else if (Clean(input.PreviewHost).Contains(':')) v.Fail("previewHost", "preview_port");
        if (Clean(input.SitesTarget) is { Length: > 0 } t && !SitesSettings.IsHost(t)) v.Fail("sitesTarget", Validator.NotValid);
        return v.Error;
    }

    protected override async ValueTask<Result<SettingsChange>> Run(Call<PagesSettings> c)
    {
        var before = await store.ReadAsync(c.Ct);
        var (domain, preview, target) = (Clean(c.In.Domain ?? before.Domain), Clean(c.In.PreviewHost ?? before.PreviewHost), Clean(c.In.SitesTarget ?? before.SitesTarget));
        // S-1: the owner cannot lock himself out: the host this app is reached at is not a host of the sites and not the preview host
        var own = new Validator();
        if (Covers(domain, c.Client.Host)) own.Fail("domain", "own_host");
        if (preview.Length > 0 && string.Equals(preview, c.Client.Host?.ToLowerInvariant(), StringComparison.Ordinal)) own.Fail("previewHost", "own_host");
        if (own.Error is { } refused) return refused;
        await store.SaveAsync(domain, preview, target, c.Ct);
        directory.Invalidate();
        await audit.AddAsync(c.Caller.Name, "pages.settings", c.Client.Address, $"domain={domain}; preview={preview}; target={target}", c.Ct);
        if (c.Recording) c.Changed("update", "settings", "pages", Shown(before), Shown(new PagesSettings(domain, preview, target)));
        return new SettingsChange(before, new PagesSettings(domain, preview, target));
    }
}
