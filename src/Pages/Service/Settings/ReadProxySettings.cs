using Base.Accounts;
using Base.Core;
using Base.Service;
using Pages.Proxy;
using Pages.Serving;
using Pages.Sites;

namespace Pages.Settings;

/// <summary>What a page sees of the proxy settings: never the key, only that there is one and its visible id.</summary>
[NoTool("shows the address the key is sent to, which stays with the person; read_settings says whether Caddy is connected")]
public sealed class ReadProxySettings(ProxySettingsStore settings, ProxyStatus status, TimeProvider clock) : Service<None, ProxySettingsDto>
{
    public override ServiceInfo Info => new(Op.Execute, PagesHost.Perm.SettingsWrite);

    protected override async ValueTask<Result<ProxySettingsDto>> Run(Call<None> c) => await ProxyDtos.OfAsync(settings, status, clock, c.Ct);
}

internal static class ProxyDtos
{
    public static async Task<ProxySettingsDto> OfAsync(ProxySettingsStore settings, ProxyStatus status, TimeProvider clock, CancellationToken ct)
    {
        var cfg = await settings.GetAsync(ct);
        var s = status.Read(clock.GetUtcNow());
        return new ProxySettingsDto(cfg.Url, cfg.Enabled, cfg.Key is not null, cfg.KeyId, cfg.Active ? s.Trouble : null, s.LastGood);
    }
}
