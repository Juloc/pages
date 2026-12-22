using Base.Core;
using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// The upload of files and of a folder (<c>/sites/{id}/upload</c>, a post only): the one <see cref="FileDrop"/> of the site page (files and folders in one box) posts here, as a multipart form, so it works without script. Every path is untrusted and goes through two checks: the base's
/// <see cref="UploadPaths.Read"/> (no <c>..</c>, no absolute path, no drive letter, caps on files, depth and bytes) and then the app's own <see cref="SitePaths.Normalize"/> inside <see cref="UploadSiteFiles"/> with the site's limits (50 MB a file,
/// 200 MB and 2000 files a site). The writing itself (the dot-file skip, the dropped folder name, the count of replaced files) is <see cref="UploadSiteFiles"/>; a stopped upload shows its real reason here.
/// <para>
/// <b>The size of the body: 100 MB.</b> A file is at most 50 MB, so a body may hold two full files; a larger post is refused (413) before the app reads it. The site's limit of 200 MB is still kept by the store, file by file, so a folder
/// that is larger is uploaded in two goes. A single post is bounded because its body is buffered on disk by the server while it is read, and a post that never ends must not fill the disk.
/// </para>
/// <para>
/// <b>One ZIP file</b> (alone, not inside a chosen folder) is unpacked by the base's <see cref="ZipFiles"/>, which checks every file before the first is read and writes nothing to disk. The same paths and caps as for a folder, one file and all
/// files together never more than a site holds; the upload is all or nothing, and the dialog names the file that stopped it.
/// </para>
/// </summary>
[Page("/sites/{id:guid}/upload", PagesHost.Perm.SitesWrite, MaxBody = SiteUploadPage.MaxBody, PostOnly = true)]
[Budget(Calls = 3, Trips = 2500)]     // one service call, but the store writes file by file (at most UploadPaths' 500 files), a few trips each
public sealed class SiteUploadPage(UploadSiteFiles upload) : Page
{
    public const int MaxBody = 100 * 1024 * 1024;

    private static readonly UploadLimits Limits = new(MaxFiles: 500, MaxDepth: 10, MaxPathLength: 240, MaxTotalBytes: MaxBody);

    // unpacked, a ZIP may be larger than the body, never larger than the site
    private static readonly UploadLimits ZipLimits = Limits with { MaxTotalBytes = SiteLimits.MaxSite };
    private static readonly ZipOptions ZipRules = new(MaxFileBytes: SiteLimits.MaxFile, Allow: static path => UploadSiteFiles.LeftOut(path) || SitePaths.Normalize(path) is not null);

    private Guid _id;
    private UploadOutcome? _stopped;       // set by Post for the dialog that Define writes after it (the same page object)
    private (Error Why, string? File)? _zipRefused;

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
        if (ZipFiles.In(files, "files") is { } packed)
        {
            var opened = await ZipFiles.OpenAsync(packed.OpenReadStream(), ZipLimits, ZipRules, c.Ct);
            if (!opened.Ok) return RefuseZip(opened.Error!, opened.Error!.Fields?.GetValueOrDefault("zip_entry"));
            using var zip = opened.Value;
            // the top folder is already off; the files are read one after another while they are written
            return await Store(c, new SiteUpload(id, [.. zip.Files.Select(f => new UploadItem(f.Path, f.Open, f.Length, false))], AllOrNothing: true));
        }
        // one field "files" for both: a plain file has its name as path, a file of a folder its path with the folder's name first. ONE folder (every file under the same first
        // part) is the site's content: its own name is dropped. Several folders, or folders and files together, keep their names, so css/a.css and js/a.css never meet.
        var read = UploadPaths.Read(files, "files", Limits);
        if (!read.Ok) return PageResult.Again(read.Error!);
        var oneFolder = read.Value.Count > 0 && read.Value.All(up => up.Path.IndexOf('/') > 0)
            && read.Value.Select(up => up.Path[..up.Path.IndexOf('/')]).Distinct(StringComparer.Ordinal).Count() == 1;
        return await Store(c, new SiteUpload(id, [.. read.Value.Select(up => new UploadItem(up.Path, up.File.OpenReadStream, up.File.Length, oneFolder))]));
    }

    private async ValueTask<PageResult> Store(PageContext c, SiteUpload input)
    {
        var result = await c.Run(upload, input);
        if (!result.Ok) return Answer.Of(result.Error!);
        var outcome = result.Value;
        var back = SiteBack.To(input.Id, "");
        if (outcome.Stopped is { } why)
        {
            if (input.AllOrNothing && outcome.Done == 0) return RefuseZip(why, outcome.StoppedAt);
            // what was written before stays: the dialog names the real reason and how far it got
            _stopped = outcome;
            return outcome.Done > 0 ? PageResult.Again(why) : Answer.Of(why);
        }
        if (outcome.Done == 0) return PageResult.Again(Error.Invalid("upload.none", "No file was chosen."));
        return outcome.Replaced > 0
            ? PageResult.Redirect(back, "hint.uploaded_replaced", [("n", outcome.Done), ("r", outcome.Replaced)])
            : PageResult.Redirect(back, "hint.uploaded", [("n", outcome.Done)]);
    }

    // without the error's fields: the dialog has no field to put them at, it writes the notice itself
    private PageResult RefuseZip(Error why, string? file)
    {
        var plain = new Error(why.Kind, why.Code, why.Message);
        _zipRefused = (plain, file);
        return PageResult.Again(plain);
    }

    public override void Define(PageBody page)
    {
        var back = "/sites/" + _id.ToString("D");
        IComponent problem = new ProblemNotice(Form.Problem);
        IComponent progress = _stopped is { Done: > 0 } s
            ? new El(Tag.P, new Say("files.upload_stopped_after", ("n", s.Done.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("path", s.StoppedAt ?? ""))).Class("muted")
            : new El(Tag.Div);
        if (_zipRefused is { } refused)
        {
            problem = Notice.Danger(new FileProblem(refused.Why, refused.File));
            progress = new El(Tag.P, new T("files.upload_nothing"));
        }
        page.Title("files.upload_failed").AddDialog(new DialogCard("files.upload_failed", back,
            [problem, progress],
            [],
            [new LinkButton(back, "common.back", ButtonKind.Primary) { IconName = Ic.Left }], 's'));
    }

    /// <summary>One sentence: the file (when the reason is about one) and the reason in words.</summary>
    private sealed class FileProblem(Error why, string? file) : IComponent
    {
        public void Write(ref Html h)
        {
            if (file is not null) { h.Text(file); h.Text(": "); }
            new ProblemText(why).Write(ref h);
        }
    }
}
