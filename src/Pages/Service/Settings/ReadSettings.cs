using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;
using Pages.Sites;

namespace Pages.Settings;

/// <summary>The tool <c>read_settings</c>: the three settings of the sites and whether the proxy app (Caddy) is connected. Never its key or the address the key is sent to.</summary>
[Tool]
public sealed class ReadSettings(PagesSettingsStore store, ProxySettingsStore proxy) : Service<None, SettingsView>
{
    public override ServiceInfo Info => new(Op.Read, PagesHost.Perm.SettingsWrite);

    protected override async ValueTask<Result<SettingsView>> Run(Call<None> c)
    {
        var s = await store.ReadAsync(c.Ct);
        return new SettingsView(s.Domain ?? "", s.PreviewHost ?? "", s.SitesTarget ?? "", (await proxy.GetAsync(c.Ct)).Active);
    }
}
