using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;
using Pages.Sites;

namespace Pages.Settings;

/// <summary>"Test connection": the public part of the grant, with the saved address and key. A wrong key is a conflict with its own code, never a lost session.</summary>
[NoTool("a page's own service; settings are the owner's")]
public sealed class TestProxy(IProxyClient client, ProxySettingsStore settings, ProxyStatus status, RouteSignal signal) : Service<None, ProxyTestDto>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SettingsWrite);

    protected override async ValueTask<Result<ProxyTestDto>> Run(Call<None> c)
    {
        if (!(await settings.GetAsync(c.Ct)).Complete) return Error.Invalid("proxy.not_configured", "Enter the address and the key first.");
        var reply = await client.GrantAsync(c.Ct);
        switch (reply.Outcome)
        {
            case ProxyOutcome.Ok:
                status.Reset();
                signal.ConfigChanged();
                var g = reply.Value!;
                return new ProxyTestDto(g.Label, g.Mode, g.Domains, g.Patterns, g.AnyName, g.Max, g.Used, g.NewNamesPerDay, g.Enabled);
            case ProxyOutcome.Unauthorized: return Error.Conflict("proxy.key_refused", "The proxy refused the key.");
            case ProxyOutcome.RateLimited: return Error.Conflict("proxy.busy", "The proxy is busy.");
            case ProxyOutcome.Invalid: return Error.Invalid("proxy.not_valid", "The proxy did not accept the request.");
            default: return Error.Conflict("proxy.unreachable", "The proxy cannot be reached.");
        }
    }
}
