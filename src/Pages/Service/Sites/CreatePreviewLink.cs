using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>A link to see a draft: a token used once, on the preview host. Without a preview host there is no preview. It writes a row (the token), so the proof of a step-up is not asked: it only opens a draft of the person's own site.</summary>
[NoTool("a page's own step: it stays a button of the page, a model has the three site tools only")]
public sealed class CreatePreviewLink(SiteStore store, PagesSettingsStore settings, IPreviewStore previews) : Service<PreviewAsk, PreviewLink>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesWrite);

    protected override async ValueTask<Result<PreviewLink>> Run(Call<PreviewAsk> c)
    {
        if (await store.FindAsync(c.UserId, c.In.Id, c.Ct) is null) return Error.NotFound();
        if ((await settings.ReadAsync(c.Ct)).PreviewHost is not { Length: > 0 } host) return Error.Conflict("preview_none", "No preview host is set.");
        var token = await previews.CreateLinkAsync(c.In.Id, c.Ct);
        return new PreviewLink($"{c.In.Scheme}://{host}{Previews.LinkPath}{token}");
    }
}
