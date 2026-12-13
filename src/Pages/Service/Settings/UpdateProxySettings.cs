using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;
using Pages.Sites;

namespace Pages.Settings;

/// <summary>The address and the switch of the proxy client. The key is another service (<see cref="ChangeProxyKey"/>, a step-up); this one keeps the saved key while the address stays on the same server (scheme, host, port) and drops it, with the switch, when the server changes: the key is only sent where it was given. It cannot be switched on without an address and a key.</summary>
[NoTool("a page's own service; settings are the owner's")]
public sealed class UpdateProxySettings(ProxySettingsStore settings, ProxyStatus status, RouteSignal signal, AuditStore audit, TimeProvider clock) : Service<ProxySettingsRequest, ProxySettingsDto>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SettingsWrite);

    protected override Error? Validate(ProxySettingsRequest input)
    {
        var v = new Validator();
        if (!string.IsNullOrWhiteSpace(input.Url) && ProxyUrl.Normalize(input.Url) is null) v.Fail("url", Validator.NotValid);
        return v.Error;
    }

    protected override async ValueTask<Result<ProxySettingsDto>> Run(Call<ProxySettingsRequest> c)
    {
        var current = await settings.GetAsync(c.Ct);
        var url = string.IsNullOrWhiteSpace(c.In.Url) ? null : ProxyUrl.Normalize(c.In.Url);
        var enabled = c.In.Enabled ?? false;
        var drop = current.Key is not null && current.Url is not null && !ProxyUrl.SameServer(current.Url, url);   // a key saved before any address was given belongs to no server yet
        if (drop) enabled = false;
        if (enabled && (url is null || current.Key is null)) return Error.Invalid("proxy.incomplete", "The address and the key are needed before it can be switched on.");
        await settings.SaveAsync(url, null, enabled, c.Ct, dropKey: drop);
        c.Wrote();
        signal.ConfigChanged();
        await audit.AddAsync(c.Caller.Name, "pages.proxy", c.Client.Address, $"enabled={enabled}; address={(url is null ? "none" : "set")}; key={(drop ? "dropped" : "kept")}", c.Ct);
        return await ProxyDtos.OfAsync(settings, status, clock, c.Ct);
    }
}
