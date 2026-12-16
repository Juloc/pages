using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>
/// Writes the files of an upload one by one, within the limits of <see cref="SiteFileStore"/>: the folder's own name (the first segment the browser puts in front) is dropped, a file whose path has a dot-segment is left out
/// (a dot-file is never part of a site), and the files that replaced one are counted. The first file that cannot be written stops the upload; what was written before stays, and the outcome says how many and where it stopped and why (review U-6, U-7).
/// </summary>
[NoTool("a page's own step: it stays a button of the page, a model has the three site tools only")]
public sealed class UploadSiteFiles(SiteStore store, SiteFileStore files) : Service<SiteUpload, UploadOutcome>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesWrite);

    protected override async ValueTask<Result<UploadOutcome>> Run(Call<SiteUpload> c)
    {
        if (await store.FindAsync(c.UserId, c.In.Id, c.Ct) is null) return Error.NotFound();
        // what is there already, to tell which files an upload replaces (P-10)
        var existing = (await files.ListAsync(c.UserId, c.In.Id, c.Ct)).Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        var (done, replaced) = (0, 0);
        foreach (var item in c.In.Items)
        {
            var path = ChosenPath(item);
            if (path.Split('/').Any(s => s.StartsWith('.'))) continue;
            if (SitePaths.Normalize(path) is not { } clean) return Finish(done, replaced, path, ReadSiteFile.PathInvalid, c);
            await using var stream = item.Open();
            var written = await files.WriteAsync(c.UserId, c.In.Id, clean, stream, item.Length, ct: c.Ct);
            if (!written.Ok) return Finish(done, replaced, clean, written.Error!, c);
            done++;
            if (existing.Remove(clean)) replaced++;
        }
        return Finish(done, replaced, null, null, c);
    }

    /// <summary>The path a file gets in the site: a folder's own name is not part of it.</summary>
    internal static string ChosenPath(UploadItem item) => item.Folder && item.Path.IndexOf('/') is var slash and > 0 ? item.Path[(slash + 1)..] : item.Path;

    private static UploadOutcome Finish(int done, int replaced, string? stoppedAt, Error? stopped, Call<SiteUpload> c)
    {
        if (done > 0) c.Wrote();
        return new UploadOutcome(done, replaced, stoppedAt, stopped);
    }
}
