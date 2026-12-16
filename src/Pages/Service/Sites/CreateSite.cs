using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>Makes a site and its folder with the start template. The name is checked against the refused names (setting) and the label of the preview host.</summary>
[NoTool("a page's own step: it stays a button of the page, a model has the three site tools only")]
public sealed class CreateSite(SiteStore store, PagesSettingsStore settings) : Service<SiteRequest, Site>
    // the name is checked in Run (the refused names come from the settings: a read)
{
    // Execute: the store keeps its own connection and the site folder with it (moved from 0.x as it is); P2 decides about the page budget
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesWrite);

    protected override async ValueTask<Result<Site>> Run(Call<SiteRequest> c)
    {
        var (name, code) = await settings.CheckNameAsync(c.In.Name, c.Ct);
        if (name is null) return PagesSettingsStore.NameError(code!);
        // the start page speaks the language of the person: their own choice, else what the browser asked for (the page passes it)
        var language = c.Caller.Language is "de" or "en" ? c.Caller.Language : c.In.Language;
        var made = await store.CreateAsync(c.UserId, name, c.Ct, language);
        if (made.Ok) c.Wrote();
        return made;
    }
}
