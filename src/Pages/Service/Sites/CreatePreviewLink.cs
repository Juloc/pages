using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>A link to see a draft: a token used once, on the preview host (https; http only for a name of this machine, <see cref="SiteAddress.Url"/>). Without a preview host there is no preview. It writes a row (the token), so the proof of a step-up is not asked: it only opens a draft of the person's own site.</summary>
[Tool]
public sealed class CreatePreviewLink(SiteStore store, PagesSettingsStore settings, IPreviewStore previews) : Service<Guid, PreviewLink>
{
    public override ServiceInfo Info => new(Op.Write, PagesHost.Perm.SitesWrite) { GoesOut = true };

    protected override async ValueTask<Result<PreviewLink>> Run(Call<Guid> c)
    {
        if (await store.FindAsync(c.UserId, c.In, c.Ct) is null) return Error.NotFound();
        if ((await settings.ReadAsync(c.Ct)).PreviewHost is not { Length: > 0 } host) return Error.Conflict("preview_none", "No preview host is set.");
        var token = await previews.CreateLinkAsync(c.In, c.Ct);
        return new PreviewLink(SiteAddress.Url(host).TrimEnd('/') + Previews.LinkPath + token);
    }
}
