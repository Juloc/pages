using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>The text of one file of a site for the editor: only a text file up to <see cref="MaxBytes"/> (anything else is "not editable"). The file is read as UTF-8; the editor never shows it as a page.</summary>
[NoTool("a page's own service; the tool door for sites is not built")]
public sealed class ReadSiteText(SiteStore store, SiteFileStore files) : Service<SitePath, SiteText>
{
    public const long MaxBytes = 2L * 1024 * 1024;

    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesRead);

    protected override Error? Validate(SitePath input) => SitePaths.Normalize(input.Path) is null ? ReadSiteFile.PathInvalid : null;

    protected override async ValueTask<Result<SiteText>> Run(Call<SitePath> c)
    {
        var clean = SitePaths.Normalize(c.In.Path)!;
        if (await store.FindAsync(c.UserId, c.In.Id, c.Ct) is null) return Error.NotFound();
        if (await files.OpenAsync(c.UserId, c.In.Id, clean, c.Ct) is not { } open) return Error.NotFound();
        if (open.File.Bytes > MaxBytes || !ContentTypes.IsText(ContentTypes.For(clean))) return Error.Invalid("not_editable", "This file cannot be edited here.");
        return new SiteText(clean, await File.ReadAllTextAsync(open.FullPath, c.Ct));
    }
}
