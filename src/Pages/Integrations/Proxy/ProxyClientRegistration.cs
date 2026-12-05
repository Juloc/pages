using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Pages.Proxy;

/// <summary>The one place that makes the <see cref="HttpClient"/> of the proxy app (the layout: every HttpClient lives in Integrations/).</summary>
public static class ProxyClientRegistration
{
    /// <summary>TryAdd: a test registers its stand-in first and keeps it.</summary>
    public static IServiceCollection AddProxyClient(this IServiceCollection services)
    {
        services.TryAddSingleton<IProxyClient>(sp => new HttpProxyClient(
            new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(5) }) { Timeout = Timeout.InfiniteTimeSpan },
            sp.GetRequiredService<IProxyConfigSource>(), sp.GetRequiredService<ILogger<HttpProxyClient>>(), sp.GetRequiredService<TimeProvider>()));
        return services;
    }
}
