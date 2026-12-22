using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>
/// Writes the files of an upload one by one, within the limits of <see cref="SiteFileStore"/>: the folder's own name (the first segment the browser puts in front) is dropped, a file whose path has a dot-segment is left out
/// (a dot-file is never part of a site), and the files that replaced one are counted. The first file that cannot be written stops the upload; what was written before stays, and the outcome says how many and where it stopped and why (review U-6, U-7).
/// An upload that is all or nothing (a ZIP) is first held against the limits of <see cref="SiteLimits"/> and the names already there, and writes nothing when one file does not fit.
/// </summary>
[NoTool("a browser's upload; a model writes files with write_site_files")]
public sealed class UploadSiteFiles(SiteStore store, SiteFileStore files) : Service<SiteUpload, UploadOutcome>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesWrite);

    protected override async ValueTask<Result<UploadOutcome>> Run(Call<SiteUpload> c)
    {
        if (await store.FindAsync(c.UserId, c.In.Id, c.Ct) is null) return Error.NotFound();
        // the whole upload is one change and so one state of the site
        var changed = await files.ChangeAsync(c.UserId, c.In.Id, "page", async change =>
        {
            // what is there already, to tell which files an upload replaces (P-10)
            var existing = (await change.ListAsync()).ToDictionary(f => f.Path, f => f.Bytes, StringComparer.Ordinal);
            var (done, replaced) = (0, 0);
            var items = c.In.Items;
            if (c.In.AllOrNothing)
            {
                // the ones that free the most space first: then the site is never larger on the way than before or after
                items = [.. items.Where(i => !LeftOut(ChosenPath(i))).OrderBy(i => i.Length - existing.GetValueOrDefault(ChosenPath(i)))];
                if (Refusal(items, existing) is { } refused) return refused;
            }
            foreach (var item in items)
            {
                var path = ChosenPath(item);
                if (LeftOut(path)) continue;
                if (SitePaths.Normalize(path) is not { } clean) return new UploadOutcome(done, replaced, path, ReadSiteFile.PathInvalid);
                await using var stream = item.Open();
                var written = await change.WriteAsync(clean, stream, item.Length);
                if (!written.Ok) return new UploadOutcome(done, replaced, clean, written.Error!);
                done++;
                if (existing.Remove(clean)) replaced++;
            }
            return new UploadOutcome(done, replaced, null, null);
        }, c.Ct, SiteActor.Of(c.Caller));
        if (changed.Value.Done > 0) c.Wrote();
        return changed.Value;
    }

    /// <summary>A file with a name that starts with a dot, or in such a folder, is never part of a site: an upload leaves it out.</summary>
    internal static bool LeftOut(string path) => path.Split('/').Any(s => s.StartsWith('.'));

    // what the writing would refuse, asked before anything is written: the same paths, limits and name clashes as the store's
    private static UploadOutcome? Refusal(IReadOnlyList<UploadItem> items, Dictionary<string, long> existing)
    {
        var folders = new HashSet<string>(existing.Keys.SelectMany(Parents), StringComparer.Ordinal);
        var (bytes, count) = (existing.Values.Sum(), existing.Count);
        foreach (var item in items)
        {
            var path = ChosenPath(item);
            if (SitePaths.Normalize(path) is null) return new UploadOutcome(0, 0, path, ReadSiteFile.PathInvalid);
            if (folders.Contains(path) || Parents(path).Any(existing.ContainsKey))
                return new UploadOutcome(0, 0, path, Error.Conflict("path_conflict", "A file and a folder cannot share a name."));
            long? old = existing.TryGetValue(path, out var was) ? was : null;
            if (SiteLimits.Check(item.Length, bytes, count, old) is { } code)
                return new UploadOutcome(0, 0, path, new Error(ErrorKind.TooLarge, code, "A limit of the site is reached."));
            bytes += item.Length - (old ?? 0);
            if (old is null) count++;
        }
        return null;
    }

    // "a/b/c.txt" lies in "a" and "a/b"
    private static IEnumerable<string> Parents(string path)
    {
        for (var at = path.IndexOf('/'); at > 0; at = path.IndexOf('/', at + 1)) yield return path[..at];
    }

    /// <summary>The path a file gets in the site: a folder's own name is not part of it.</summary>
    internal static string ChosenPath(UploadItem item) => item.Folder && item.Path.IndexOf('/') is var slash and > 0 ? item.Path[(slash + 1)..] : item.Path;
}
