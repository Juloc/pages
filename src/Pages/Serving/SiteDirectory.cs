using System.Collections.Concurrent;
using System.Text.Json;
using Base.Data;
using Base.Web.Settings;
using Pages.Sites;

namespace Pages.Serving;

/// <summary>What the sites port needs to know about a site to answer for it.</summary>
public sealed record ServedSite(Guid Id, string Name, bool External, bool FallbackIndex = false);

public sealed record FileFacts(long Bytes, string Type, byte[] Sha256);

/// <summary>What the sites port asks to find the site behind a host name, and a file in it.</summary>
public interface ISiteDirectory
{
    /// <summary>The published site that has this host name (normalised: no port), or null (a draft, an unknown name and a foreign host all give null).</summary>
    Task<ServedSite?> FindPublishedAsync(string host, CancellationToken ct);
    /// <summary>The preview host of the installation (normalised), or null when there is none.</summary>
    Task<string?> PreviewHostAsync(CancellationToken ct);
    /// <summary>The facts about a file of a site, or null.</summary>
    Task<FileFacts?> FindFileAsync(Guid siteId, string path, CancellationToken ct);
}

/// <summary>
/// The directory in the database (the sites port's own pool), with a short memory so a busy site does not ask the database for every request.
/// Whoever changes a site calls <see cref="Invalidate"/>; an answer that was being looked up while that happened is not kept (the version).
/// </summary>
public sealed class SiteDirectory(SitesDb sitesDb, SettingsStore settings, TimeProvider? timeProvider = null) : ISiteDirectory
{
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;          // CODE-05
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(5);
    public const int MaxCached = 1000;

    private sealed record Config(DateTimeOffset Until, string? Domain, string? Preview);

    private readonly ConcurrentDictionary<string, (DateTimeOffset Until, ServedSite? Site)> _sites = new();
    private Config? _config;
    private int _version;

    public void Invalidate() { Interlocked.Increment(ref _version); _sites.Clear(); _config = null; }

    private async Task<Config> ConfigAsync(CancellationToken ct)
    {
        if (_config is { } c && c.Until > clock.GetUtcNow()) return c;
        var version = _version;
        var all = await settings.GetInstanceAsync(ct);
        string? Get(string key) => all.TryGetValue(key, out var json) && JsonSerializer.Deserialize<string>(json) is { Length: > 0 } v ? HostNames.Normalize(v) : null;
        var fresh = new Config(clock.GetUtcNow() + Ttl, Get(SitesSettings.Domain), Get(SitesSettings.PreviewHost));
        if (version == _version) _config = fresh;
        return fresh;
    }

    public async Task<string?> PreviewHostAsync(CancellationToken ct) => (await ConfigAsync(ct)).Preview;

    public async Task<ServedSite?> FindPublishedAsync(string host, CancellationToken ct)
    {
        var config = await ConfigAsync(ct);
        // a host that can never be a site is not looked up and not remembered
        var name = host.Length <= 253 && host != config.Preview ? NameOf(host, config.Domain) : null;
        if (name is null) return null;
        if (_sites.TryGetValue(host, out var hit) && hit.Until > clock.GetUtcNow()) return hit.Site;
        var version = _version;
        var site = await sitesDb.Data.FirstAsync(
            "select id, name, external, fallback_index from sites where name = $1 and state = 'published'", r => new ServedSite(r.GetGuid(0), r.GetString(1), r.GetBoolean(2), r.GetBoolean(3)), ct, name);
        if (version == _version)
        {
            if (_sites.Count >= MaxCached) _sites.Clear();            // hostile host names cannot fill the memory
            _sites[host] = (clock.GetUtcNow() + Ttl, site);
        }
        return site;
    }

    /// <summary>Whether the host is the preview host or the name of an existing site (published or not): the app's own port refuses those with 421.</summary>
    public async Task<bool> IsSiteOrPreviewHostAsync(string host, CancellationToken ct)
    {
        var config = await ConfigAsync(ct);
        if (config.Preview is not null && host == config.Preview) return true;
        return NameOf(host, config.Domain) is { } name && await sitesDb.Data.ScalarAsync<bool>("select exists (select 1 from sites where name = $1)", ct, name);
    }

    public Task<FileFacts?> FindFileAsync(Guid siteId, string path, CancellationToken ct) =>
        sitesDb.Data.FirstAsync("select bytes, type, sha256 from site_files where site_id = $1 and path = $2", r => new FileFacts(r.GetInt64(0), r.GetString(1), r.GetFieldValue<byte[]>(2)), ct, siteId, path);

    /// <summary>"blog.example.com" under the domain "example.com" is the site "blog"; a host with more labels or another domain is nothing. Both normalised.</summary>
    public static string? NameOf(string host, string? domain)
    {
        if (string.IsNullOrEmpty(domain) || !host.EndsWith("." + domain, StringComparison.Ordinal)) return null;
        var label = host[..^(domain.Length + 1)];
        return label.Length is > 0 and <= SiteNames.MaxLength && !label.Contains('.') ? label : null;
    }
}
