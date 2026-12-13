using Base.Core;
using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// The upload of files and of a folder (<c>/sites/{id}/upload</c>, a post only): the two <see cref="FileDrop"/>s of the site page post here, as a multipart form, so it works without script. Every path is untrusted and goes through two checks: the base's
/// <see cref="UploadPaths.Read"/> (no <c>..</c>, no absolute path, no drive letter, caps on files, depth and bytes) and then the app's own <see cref="SitePaths.Normalize"/> inside <see cref="WriteSiteFile"/> with the site's limits (50 MB a file,
/// 200 MB and 2000 files a site). A file whose path has a dot-segment is left out, as it always was. The folder's own name (the first segment, which the browser puts in front) is dropped.
/// <para>
/// <b>The size of the body: 100 MB.</b> A file is at most 50 MB, so a body may hold two full files; a larger post is refused (413) before the app reads it. The site's limit of 200 MB is still kept by the store, file by file, so a folder
/// that is larger is uploaded in two goes. A single post is bounded because its body is buffered on disk by the server while it is read, and a post that never ends must not fill the disk.
/// </para>
/// </summary>
[Page("/sites/{id:guid}/upload", PagesHost.Perm.SitesWrite, MaxBody = SiteUploadPage.MaxBody, PostOnly = true, ResumeOnStepUp = false)]
[Budget(Calls = 500, Trips = 2500)]     // one service call per file, at most UploadPaths' 500 files; every call is a few trips of the old store
public sealed class SiteUploadPage(WriteSiteFile write, ReadSiteFiles readFiles) : Page
{
    public const int MaxBody = 100 * 1024 * 1024;

    private static readonly UploadLimits Limits = new(MaxFiles: 500, MaxDepth: 10, MaxPathLength: 240, MaxTotalBytes: MaxBody);

    private Guid _id;

    public override ValueTask Load(PageContext c)
    {
        _id = c.RouteGuid("id") ?? Guid.Empty;
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = c.RouteGuid("id") ?? Guid.Empty;
        IFormFileCollection files;
        try { files = (await c.Request.ReadFormAsync(c.Ct)).Files; }
        catch (InvalidDataException) { return PageResult.Fail(Error.Invalid("invalid", "The form could not be read.")); }
        // what is there already, to tell which files an upload replaces (P-10)
        var listed = await c.Run(readFiles, id);
        if (!listed.Ok) return PageResult.From(listed.Error!);
        var existing = listed.Value.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        var done = 0;
        var replaced = 0;
        foreach (var (field, folder) in new[] { ("files", false), ("folder", true) })
        {
            var read = UploadPaths.Read(files, field, Limits);
            if (!read.Ok) return PageResult.Again(read.Error!);
            foreach (var up in read.Value)
            {
                var path = folder && up.Path.IndexOf('/') is var slash and > 0 ? up.Path[(slash + 1)..] : up.Path;
                if (path.Split('/').Any(s => s.StartsWith('.'))) continue;                       // a dot-file is never part of a site
                await using var stream = up.File.OpenReadStream();
                var result = await c.Run(write, new SiteFileWrite(id, path, stream, up.File.Length));
                if (!result.Ok) return done > 0 ? PageResult.Redirect("/sites/" + id.ToString("D"), "hint.uploaded_some", [("n", done)]) : Answer.Of(result.Error!);
                done++;
                if (existing.Remove(path)) replaced++;
            }
        }
        if (done == 0) return PageResult.Again(Error.Invalid("upload.none", "No file was chosen."));
        return replaced > 0
            ? PageResult.Redirect("/sites/" + id.ToString("D"), "hint.uploaded_replaced", [("n", done), ("r", replaced)])
            : PageResult.Redirect("/sites/" + id.ToString("D"), "hint.uploaded", [("n", done)]);
    }

    public override void Define(PageBody page)
    {
        var back = "/sites/" + _id.ToString("D");
        page.Title("files.upload_failed").AddDialog(new DialogCard("files.upload_failed", back,
            [new ProblemNotice(Form.Problem)],
            [],
            [new LinkButton(back, "common.back", ButtonKind.Primary) { IconName = Ic.Left }], 's'));
    }
}
