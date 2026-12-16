using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>The text of one file of a site for the editor: only a text file up to <see cref="MaxBytes"/> (anything else is "not editable"). The file is read as UTF-8; the editor never shows it as a page.</summary>
[NoTool("a page's own step: it stays a button of the page, a model has the three site tools only")]
public sealed class ReadSiteText(SiteStore store, SiteFileStore files) : Service<SitePath, SiteText>
{
    public const long MaxBytes = 2L * 1024 * 1024;

    /// <summary>The one rule for "the editor is offered": a text type up to <see cref="MaxBytes"/> (review U-16). The site page and this service both ask it.</summary>
    public static bool Offers(string contentType, long bytes) => bytes <= MaxBytes && ContentTypes.IsText(contentType);

    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesRead);

    protected override Error? Validate(SitePath input) => SitePaths.Normalize(input.Path) is null ? ReadSiteFile.PathInvalid : null;

    protected override async ValueTask<Result<SiteText>> Run(Call<SitePath> c)
    {
        var clean = SitePaths.Normalize(c.In.Path)!;
        if (await store.FindAsync(c.UserId, c.In.Id, c.Ct) is null) return Error.NotFound();
        if (await files.OpenAsync(c.UserId, c.In.Id, clean, c.Ct) is not { } open) return Error.NotFound();
        if (!Offers(ContentTypes.For(clean), open.File.Bytes)) return Error.Invalid("not_editable", "This file cannot be edited here.");
        return new SiteText(clean, await File.ReadAllTextAsync(open.FullPath, c.Ct));
    }
}
