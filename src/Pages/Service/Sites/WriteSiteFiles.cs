using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>
/// The tool <c>write_site_files</c>: adds or changes several files of a site (text or base64) and keeps all others. Everything is checked before the first byte is written (the paths and contents as for <see cref="ReplaceSiteFiles"/>,
/// and the limits of the site with these files added); the whole call is ONE state (<see cref="SiteFileStore.ChangeAsync"/>), named in <c>id</c>, which <c>undo_site_change</c> takes back.
/// A file that cannot be written midway (a file where a folder is) stops the call: the files before it stay written and are part of that state, and the error names the path.
/// </summary>
[Tool]
public sealed class WriteSiteFiles(SiteStore store, SiteFileStore files) : Service<ReplaceFiles, FilesWritten>
{
    public override ServiceInfo Info => new(Op.Write, PagesHost.Perm.SitesWrite) { Undo = typeof(UndoSiteChange), GoesOut = false };

    protected override async ValueTask<Result<FilesWritten>> Run(Call<ReplaceFiles> c)
    {
        if (await store.FindAsync(c.UserId, c.In.Id, c.Ct) is null) return Error.NotFound();
        return await AddAsync(files, c.UserId, c.In.Id, c.In.Files, "write_site_files", SiteActor.Of(c.Caller), c.Ct);
    }

    /// <summary>Writes the files into a site of the person (who was checked already) as one state.</summary>
    internal static async ValueTask<Result<FilesWritten>> AddAsync(SiteFileStore files, Guid userId, Guid siteId, IReadOnlyList<ReplaceFile>? given, string via, string by, CancellationToken ct)
    {
        var set = ReplaceSiteFiles.Prepare(given);
        if (!set.Ok) return set.Error!;
        var (items, total) = set.Value;

        var done = await files.ChangeAsync(userId, siteId, via, async change =>
        {
            // the site with these files added must fit: checked under the site's lock, before anything is written
            var sizes = (await change.ListAsync()).ToDictionary(f => f.Path, f => f.Bytes, StringComparer.Ordinal);
            foreach (var (path, bytes) in items) sizes[path] = bytes.Length;
            if (sizes.Count > SiteLimits.MaxFiles) return new Error(ErrorKind.TooLarge, "too_many_files", $"A site holds at most {SiteLimits.MaxFiles} files.");
            if (sizes.Values.Sum() > SiteLimits.MaxSite) return new Error(ErrorKind.TooLarge, "site_too_large", "The site would be larger than 200 MB.");
            var written = 0;
            foreach (var (path, bytes) in items)
            {
                using var body = new MemoryStream(bytes, writable: false);
                var one = await change.WriteAsync(path, body, bytes.Length);
                if (!one.Ok) return new Error(one.Error!.Kind, one.Error.Code, $"{one.Error.Message} ({path}; {written} of {items.Count} files were written before it)");
                written++;
            }
            return (Error?)null;
        }, ct, by);
        if (done.Value is { } error) return error;
        return new FilesWritten(items.Count, total, done.State);
    }
}
