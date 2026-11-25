using System.Collections.Concurrent;
using System.Text.Json;
using Base.Data;
using Base.Web.Settings;
using Npgsql;

namespace Pages.Serving;

/// <summary>What the sites port needs to know about a site to answer for it.</summary>
public sealed record ServedSite(Guid Id, string Name, bool External);

/// <summary>What the sites port asks to find the site behind a host name, and a file in it.</summary>
public interface ISiteDirectory
{
    /// <summary>The published site that has this host name, or null (a draft, an unknown name and a foreign host all give null).</summary>
    Task<ServedSite?> FindPublishedAsync(string host, CancellationToken ct);
    /// <summary>The preview host of the installation, or null when there is none.</summary>
    Task<string?> PreviewHostAsync(CancellationToken ct);
    /// <summary>The facts about a file of a site, or null.</summary>
    Task<FileFacts?> FindFileAsync(Guid siteId, string path, CancellationToken ct);
}

public sealed record FileFacts(long Bytes, string Type, byte[] Sha256);

/// <summary>
/// The directory in the database, with a short memory (a few seconds) so a busy site does not ask the database for every request.
/// Whoever changes a site calls <see cref="Invalidate"/>, so a change shows at once on this installation.
/// </summary>
public sealed class SiteDirectory(NpgsqlDataSource db, SettingsStore settings) : ISiteDirectory
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(5);
    private readonly ConcurrentDictionary<string, (DateTimeOffset Until, ServedSite? Site)> _sites = new();
    private (DateTimeOffset Until, string? Domain, string? Preview) _settings;

    public void Invalidate() { _sites.Clear(); _settings = default; }

    private async Task<(string? Domain, string? Preview)> SettingsAsync(CancellationToken ct)
    {
        var s = _settings;
        if (s.Until > DateTimeOffset.UtcNow) return (s.Domain, s.Preview);
        var all = await settings.GetInstanceAsync(ct);
        string? Get(string key) => all.TryGetValue(key, out var json) && JsonSerializer.Deserialize<string>(json) is { Length: > 0 } v ? v : null;
        s = (DateTimeOffset.UtcNow + Ttl, Get(SitesSettings.Domain), Get(SitesSettings.PreviewHost));
        _settings = s;
        return (s.Domain, s.Preview);
    }

    public async Task<string?> PreviewHostAsync(CancellationToken ct) => (await SettingsAsync(ct)).Preview;

    public async Task<ServedSite?> FindPublishedAsync(string host, CancellationToken ct)
    {
        if (_sites.TryGetValue(host, out var hit) && hit.Until > DateTimeOffset.UtcNow) return hit.Site;
        var (domain, preview) = await SettingsAsync(ct);
        var name = NameOf(host, domain);
        // the preview host is never a site's host, whatever the name
        var site = name is null || host == preview ? null : await db.FirstAsync(
            "select id, name, external from sites where name = $1 and state = 'published'", r => new ServedSite(r.GetGuid(0), r.GetString(1), r.GetBoolean(2)), ct, name);
        if (_sites.Count > 1000) _sites.Clear();                 // hostile host names cannot fill the memory
        _sites[host] = (DateTimeOffset.UtcNow + Ttl, site);
        return site;
    }

    public Task<FileFacts?> FindFileAsync(Guid siteId, string path, CancellationToken ct) =>
        db.FirstAsync("select bytes, type, sha256 from site_files where site_id = $1 and path = $2", r => new FileFacts(r.GetInt64(0), r.GetString(1), r.GetFieldValue<byte[]>(2)), ct, siteId, path);

    /// <summary>"blog.example.com" under the domain "example.com" is the site "blog"; a host with more labels or another domain is nothing.</summary>
    public static string? NameOf(string host, string? domain)
    {
        if (string.IsNullOrEmpty(domain) || !host.EndsWith("." + domain, StringComparison.Ordinal)) return null;
        var label = host[..^(domain.Length + 1)];
        return label.Length is > 0 and <= Pages.Sites.SiteNames.MaxLength && !label.Contains('.') ? label : null;
    }
}
