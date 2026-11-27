using System.Text.Json;
using Base.Web.Settings;

namespace Pages.Serving;

/// <summary>The two settings that decide which host names the sites port answers to.</summary>
public static class SitesSettings
{
    /// <summary>The domain the sites live under: a site "blog" is served as <c>blog.&lt;domain&gt;</c>. A port may follow (for trying on this machine).</summary>
    public const string Domain = "pages.domain";
    /// <summary>The one host that shows drafts (a preview host of its own, never a site's host). Empty: there is no preview.</summary>
    public const string PreviewHost = "pages.previewHost";
    /// <summary>Where the proxy reaches the sites port from outside the container (host:port as the stack publishes it). Only shown in the hand instruction.</summary>
    public const string SitesTarget = "pages.sitesTarget";

    public static IReadOnlyList<SettingRule> Rules { get; } =
    [
        new SettingRule(Domain, SettingScope.Instance, v => Host(v)),
        new SettingRule(PreviewHost, SettingScope.Instance, v => Host(v)),
        new SettingRule(SitesTarget, SettingScope.Instance, v => Host(v)),
    ];

    /// <summary>Lower case letters, digits, dots and dashes, labels not starting or ending with a dash, an optional port. Empty clears it.</summary>
    public static bool IsHost(string s)
    {
        var colon = s.LastIndexOf(':');
        var name = colon < 0 ? s : s[..colon];
        if (colon >= 0 && (!int.TryParse(s[(colon + 1)..], out var port) || port is < 1 or > 65535)) return false;
        if (name.Length is 0 or > 200) return false;
        return name.Split('.').All(l => l.Length is > 0 and <= 63 && l[0] != '-' && l[^1] != '-' && l.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'));
    }

    private static string? Host(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.String || v.GetString()?.Trim().ToLowerInvariant() is not { } s) return null;
        return s.Length == 0 || IsHost(s) ? JsonSerializer.Serialize(s) : null;
    }
}
