using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>"Check now": one more look at the proxy, whatever the schedule says. Changes nothing in the database.</summary>
[NoTool("a page's own step: it stays a button of the page, a model has the three site tools only")]
public sealed class CheckRoute(SiteStore store, RouteSignal signal) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SitesWrite);

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        if (await store.FindAsync(c.UserId, c.In, c.Ct) is null) return Error.NotFound();
        signal.RequestPoll();
        return new None();
    }
}
