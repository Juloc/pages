using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>Publishes a site: it is served at once, and (with the proxy client on) its route is asked for. Without a domain a site has no address, so it is refused (<c>domain_none</c>).</summary>
[NoTool("a page's own step: it stays a button of the page, a model has the three site tools only")]
public sealed class PublishSite(SiteStore store, PagesSettingsStore settings, AuditStore audit) : Service<Guid, Site>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesWrite);

    protected override async ValueTask<Result<Site>> Run(Call<Guid> c)
    {
        if (string.IsNullOrEmpty((await settings.ReadAsync(c.Ct)).Domain)) return Error.Conflict("domain_none", "No domain is set.");
        if (await store.SetStateAsync(c.UserId, c.In, true, c.Ct) is not { } site) return Error.NotFound();
        c.Wrote();
        await audit.AddAsync(c.Caller.Name, "site.publish", c.Client.Address, site.Name, c.Ct);
        return site;
    }
}

/// <summary>Takes a site back to a draft: at once, it answers 404 again.</summary>
[NoTool("a page's own step: it stays a button of the page, a model has the three site tools only")]
public sealed class UnpublishSite(SiteStore store, AuditStore audit) : Service<Guid, Site>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesWrite);

    protected override async ValueTask<Result<Site>> Run(Call<Guid> c)
    {
        if (await store.SetStateAsync(c.UserId, c.In, false, c.Ct) is not { } site) return Error.NotFound();
        c.Wrote();
        await audit.AddAsync(c.Caller.Name, "site.unpublish", c.Client.Address, site.Name, c.Ct);
        return site;
    }
}
