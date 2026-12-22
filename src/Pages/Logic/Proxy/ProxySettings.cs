using System.Text.Json;
using Base.Accounts;
using Base.Web.Settings;

namespace Pages.Proxy;

/// <summary>The three settings of the proxy app. The key is only ever used, never shown; the browser gets "key set" and the visible id.</summary>
public sealed record ProxyConfig(string? Url, string? Key, bool Enabled)
{
    public bool Complete => Url is not null && Key is not null;
    /// <summary>Switched on and complete: only then does the client do anything (without it the app works alone).</summary>
    public bool Active => Enabled && Complete;
    public string? KeyId => ProxyKeys.IdOf(Key);
}

public interface IProxyConfigSource
{
    Task<ProxyConfig> GetAsync(CancellationToken ct = default);
}

/// <summary>
/// Where the settings live: <c>instance_settings</c>, under keys of their own that no generic rule knows, so the plain settings API can neither read nor write
/// them (OPS-03). The key is encrypted with the key that is not in the database (<see cref="SecretBox"/>) and is never sent to a browser (AUTH-13).
/// The same pattern as the base's hub settings.
/// </summary>
public sealed class ProxySettingsStore(SettingsStore store, SecretBox box) : IProxyConfigSource
{
    public const string UrlKey = "pages.proxy.url", KeyKey = "pages.proxy.key", EnabledKey = "pages.proxy.enabled";

    /// <summary>The same as <see cref="ProxyConfig.Active"/> as an SQL condition, for a statement that must know it without a second read (a key that cannot be decrypted counts as set here).</summary>
    public const string ActiveSql =
        $"(select count(*) = 3 from instance_settings where (key in ('{UrlKey}', '{KeyKey}') and value #>> '{{}}' <> '') or (key = '{EnabledKey}' and value #>> '{{}}' = 'true'))";

    // the key is bound to this fixed owner id, so it cannot be moved to another row of the table
    private static readonly Guid KeyOwner = new("7a1d9a52-3c0e-4b1f-8e47-5d2c6b9f0e33");

    private static string? Text(IReadOnlyDictionary<string, string> all, string key) =>
        all.TryGetValue(key, out var json) && JsonDocument.Parse(json).RootElement is { ValueKind: JsonValueKind.String } e ? e.GetString() : null;

    public async Task<ProxyConfig> GetAsync(CancellationToken ct = default)
    {
        var all = await store.GetInstanceAsync(ct);
        string? key = null;
        if (Text(all, KeyKey) is { Length: > 0 } sealedValue)
        {
            try { key = box.Decrypt(Convert.FromBase64String(sealedValue), KeyOwner); }
            catch (FormatException) { /* damaged: as if not set */ }
        }
        return new ProxyConfig(Text(all, UrlKey) is { Length: > 0 } u ? u : null, key, all.TryGetValue(EnabledKey, out var on) && on == "true");
    }

    public async Task SaveAsync(string? url, string? newKey, bool enabled, CancellationToken ct = default, bool dropKey = false)
    {
        if (dropKey) await store.DeleteInstanceAsync(KeyKey, ct);
        if (url is null) await store.DeleteInstanceAsync(UrlKey, ct); else await store.SetInstanceAsync(UrlKey, JsonSerializer.Serialize(url), ct);
        if (newKey is not null) await store.SetInstanceAsync(KeyKey, JsonSerializer.Serialize(Convert.ToBase64String(box.Encrypt(newKey, KeyOwner))), ct);
        await store.SetInstanceAsync(EnabledKey, JsonSerializer.Serialize(enabled), ct);
    }
}

/// <summary>What an address of the proxy app's door may look like, and what a key looks like.</summary>
public static class ProxyUrl
{
    /// <summary>Whether two normalized addresses reach the same server: same scheme, host and port (the path may differ). A missing address is a different place.</summary>
    public static bool SameServer(string? a, string? b)
    {
        if (a is null || b is null) return a is null && b is null;
        return Uri.TryCreate(a, UriKind.Absolute, out var x) && Uri.TryCreate(b, UriKind.Absolute, out var y)
            && x.Scheme == y.Scheme && string.Equals(x.Host, y.Host, StringComparison.OrdinalIgnoreCase) && x.Port == y.Port;
    }

    /// <summary>http or https only, no user info, query or fragment. A path is kept (the door is <c>/api/apps/v1</c>), a trailing slash goes. Null when not valid.</summary>
    public static string? Normalize(string? input)
    {
        var text = (input ?? "").Trim();
        if (text.Length is 0 or > 200 || text.Any(char.IsControl) || !Uri.TryCreate(text, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.Host.Length == 0) return null;
        if (text.Contains('?') || text.Contains('#') || text.Contains('@')) return null;
        return uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }
}

public static class ProxyKeys
{
    public const string Prefix = "cdy_";
    public const int MaxLength = 120;

    /// <summary>The shape <c>cdy_&lt;id&gt;_&lt;secret&gt;</c>: printable ASCII without blanks, an id without underscore. Whether the key works only the proxy knows.</summary>
    public static bool IsValid(string? key) => IdOf(key) is not null;

    /// <summary>The visible part, <c>cdy_&lt;id&gt;</c>, or null when the text does not have the shape.</summary>
    public static string? IdOf(string? key)
    {
        if (key is null || key.Length is < 12 or > MaxLength || !key.StartsWith(Prefix, StringComparison.Ordinal) || key.Any(c => c <= ' ' || c > '~')) return null;
        var parts = key.Split('_', 3);
        return parts.Length == 3 && parts[1].Length is >= 1 and <= 24 && parts[2].Length > 0 ? Prefix + parts[1] : null;
    }
}
