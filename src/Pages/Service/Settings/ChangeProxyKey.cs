using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;
using Pages.Sites;

namespace Pages.Settings;

/// <summary>Sets the key of the proxy app. A step-up (AUTH-15): the key lets this app ask for certificates. The key itself is never written anywhere (not into the audit, not into an answer): only that it was changed.</summary>
[NoTool("the key of another app stays with the person: a secret, with a step-up")]
public sealed class ChangeProxyKey(ProxySettingsStore settings, ProxyStatus status, RouteSignal signal, AuditStore audit, TimeProvider clock) : Service<ProxyKeyRequest, ProxySettingsDto>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SettingsWrite) { StepUp = "pages.proxy_key", Secret = true };

    protected override Error? Validate(ProxyKeyRequest input)
    {
        var v = new Validator();
        if (!ProxyKeys.IsValid(input.Key?.Trim())) v.Fail("key", Validator.NotValid);
        return v.Error;
    }

    protected override async ValueTask<Result<ProxySettingsDto>> Run(Call<ProxyKeyRequest> c)
    {
        var current = await settings.GetAsync(c.Ct);
        await settings.SaveAsync(current.Url, c.In.Key!.Trim(), current.Enabled, c.Ct);
        c.Wrote();
        status.Reset();
        signal.ConfigChanged();
        await audit.AddAsync(c.Caller.Name, "pages.proxy", c.Client.Address, $"enabled={current.Enabled}; address={(current.Url is null ? "none" : "set")}; key=changed", c.Ct);
        return await ProxyDtos.OfAsync(settings, status, clock, c.Ct);
    }
}
