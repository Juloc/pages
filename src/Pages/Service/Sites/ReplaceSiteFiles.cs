using System.Text;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>
/// The tool <c>replace_site_files</c>: makes the files of one of the person's sites exactly the files given (a script that updates a status page). Everything is checked before the first byte is written:
/// at least one file, every path through <see cref="SitePaths.Normalize"/> (a name that starts with a dot is refused here, not skipped as in the upload form), no path twice, exactly one of text or base64 per file,
/// every file within <see cref="SiteLimits.MaxFile"/>, the new set within <see cref="SiteLimits.MaxSite"/> and <see cref="SiteLimits.MaxFiles"/>. Then each file goes through <see cref="SiteFileStore.WriteAsync"/> (the checks of the
/// upload form) and every old file that is not in the set is deleted. The state, the name and the route of the site are untouched.
/// <para>There is no transaction across files (the store has none): when a write fails midway, the files before it stay replaced, the rest and the old files that were to go stay as they were (the same as the upload),
/// and the error names the path. Writing comes before deleting, so a failed replace never leaves the site emptier than before. The whole replace is one change and is saved as ONE state of the site (<see cref="SiteVersionStore"/>): the files it replaced or removed are kept, so nothing is lost, and the answer's <c>id</c> is the new state, which <c>undo_site_change</c> takes back (decision of the owner, 22 December 2026: a state before an overwrite that can be brought back makes the overwrite routine, <see cref="ServiceInfo.Undo"/>). A write that fails midway still books a state of what it did change.
/// Danger is routine, not dangerous: the person frees the tool once on the AI tools page and a script may then run it unattended (TOOL-03).</para>
/// </summary>
[Tool(Main = true)]
public sealed class ReplaceSiteFiles(SiteStore store, SiteFileStore files) : Service<ReplaceFiles, ReplaceOutcome>
{
    public override ServiceInfo Info => new(Op.Write, PagesHost.Perm.SitesWrite) { Undo = typeof(UndoSiteChange), GoesOut = false };

    protected override async ValueTask<Result<ReplaceOutcome>> Run(Call<ReplaceFiles> c)
    {
        // a site of somebody else answers like one that does not exist (DATA-03)
        if (await store.FindAsync(c.UserId, c.In.Id, c.Ct) is null) return Error.NotFound();
        var set = Prepare(c.In.Files);
        if (!set.Ok) return set.Error!;
        var (items, total) = set.Value;

        // the whole replace is one change and so one state: the state before is kept, and the answer names the new one (the id for undo_site_change)
        var done = await files.ChangeAsync(c.UserId, c.In.Id, "replace_site_files", async change =>
        {
            var written = 0;
            foreach (var (path, bytes) in items)
            {
                using var body = new MemoryStream(bytes, writable: false);
                var one = await change.WriteAsync(path, body, bytes.Length);
                if (!one.Ok) return (Error: new Error(one.Error!.Kind, one.Error.Code, $"{one.Error.Message} ({path}; {written} of {items.Count} files were written before it, nothing was removed)"), Written: written, Removed: 0);
                written++;
            }
            var keep = items.Select(i => i.Path).ToHashSet(StringComparer.Ordinal);
            var removed = 0;
            foreach (var old in await change.ListAsync())
                if (!keep.Contains(old.Path) && await change.DeleteAsync(old.Path)) removed++;
            return (Error: (Error?)null, Written: written, Removed: removed);
        }, c.Ct, SiteActor.Of(c.Caller));
        if (done.Value.Error is { } error) return error;
        return new ReplaceOutcome(done.Value.Written, done.Value.Removed, total, done.State);
    }

    /// <summary>Checks the whole set and decodes it; nothing is written yet. The first fault is the answer and names the path.</summary>
    internal static Result<(List<(string Path, byte[] Bytes)> Items, long Total)> Prepare(IReadOnlyList<ReplaceFile>? given)
    {
        if (given is null or { Count: 0 }) return Error.Invalid("upload.none", "No file was given: at least one file is needed.");
        if (given.Count > SiteLimits.MaxFiles) return new Error(ErrorKind.TooLarge, "too_many_files", $"A site holds at most {SiteLimits.MaxFiles} files.");
        var items = new List<(string Path, byte[] Bytes)>(given.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        foreach (var f in given)
        {
            // Normalize refuses empty, "..", a leading or trailing "/" and every name that starts with a dot (".env", "a/.git/x"): refused here, never skipped
            if (SitePaths.Normalize(f?.Path) is not { } path) return Error.Invalid("path_invalid", $"The path is not allowed (no dot-names, no \"..\", no leading slash): {f?.Path}");
            if (!seen.Add(path)) return Error.Invalid("path_twice", $"The path is given twice: {path}");
            if ((f!.Text is null) == (f.Base64 is null)) return Error.Invalid("file_content", $"Give exactly one of text or base64 for the file: {path}");
            byte[] bytes;
            if (f.Text is not null) bytes = Encoding.UTF8.GetBytes(f.Text);
            else
            {
                // the size a base64 text can hold is known before it is decoded, so a huge text is refused without making a copy
                if (f.Base64!.Length / 4L * 3 > SiteLimits.MaxFile + 3) return new Error(ErrorKind.TooLarge, "file_too_large", $"This file is larger than 50 MB: {path}");
                try { bytes = Convert.FromBase64String(f.Base64); }
                catch (FormatException) { return Error.Invalid("base64_invalid", $"The base64 text is not valid: {path}"); }
            }
            if (bytes.Length > SiteLimits.MaxFile) return new Error(ErrorKind.TooLarge, "file_too_large", $"This file is larger than 50 MB: {path}");
            total += bytes.Length;
            if (total > SiteLimits.MaxSite) return new Error(ErrorKind.TooLarge, "site_too_large", $"The site would be larger than 200 MB: {path}");
            items.Add((path, bytes));
        }
        return (items, total);
    }
}
