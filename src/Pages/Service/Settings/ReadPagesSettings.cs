using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;
using Pages.Sites;

namespace Pages.Settings;

/// <summary>The three settings of the sites: domain, preview host and sites target.</summary>
[NoTool("a page's own service; settings are the owner's")]
public sealed class ReadPagesSettings(PagesSettingsStore store) : Service<None, PagesSettings>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SettingsWrite);

    protected override async ValueTask<Result<PagesSettings>> Run(Call<None> c) => await store.ReadAsync(c.Ct);
}
