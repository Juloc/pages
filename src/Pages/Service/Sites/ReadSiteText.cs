using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>
/// The tool <c>read_site_text</c>: the text of one text file of a site, at most <see cref="MaxBytes"/> (the editor's own read, <see cref="ReadEditorText"/>, has a larger limit).
/// Transient: the text is for the moment, a client does not keep it. The door cuts a long answer and takes out what looks like a secret; the tool's description says so.
/// </summary>
[Tool]
public sealed class ReadSiteText(SiteStore store, SiteFileStore files) : Service<SitePath, SiteText>
{
    public const long MaxBytes = 200_000;

    public override ServiceInfo Info => new(Op.Read, PagesHost.Perm.SitesRead) { Transient = true };

    protected override Error? Validate(SitePath input) => SitePaths.Normalize(input.Path) is null ? ReadSiteFile.PathInvalid : null;

    protected override async ValueTask<Result<SiteText>> Run(Call<SitePath> c)
    {
        var clean = SitePaths.Normalize(c.In.Path)!;
        if (await store.FindAsync(c.UserId, c.In.Id, c.Ct) is null) return Error.NotFound();
        if (await files.OpenAsync(c.UserId, c.In.Id, clean, c.Ct) is not { } open) return Error.NotFound();
        if (!ContentTypes.IsText(ContentTypes.For(clean)) || open.File.Bytes > MaxBytes) return Error.Invalid("not_readable_text", "Only a text file of at most 200 KB can be read.");
        return new SiteText(clean, await File.ReadAllTextAsync(open.FullPath, c.Ct));
    }
}
