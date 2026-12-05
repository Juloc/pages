using System.Net;
using System.Net.Sockets;

namespace Pages.Serving;

/// <summary>
/// The two ports of the app: the app's own and the sites'. In production they are bound in code, 8080 and 8081, and nothing in the environment changes them (the split of <see cref="SiteServer.BranchOf"/> is by these numbers and
/// by nothing a client sends). A tool that starts the app on a port of its own (<c>base/tools/walkthrough.sh</c> and <c>check.sh</c>, <c>dotnet run</c>) sets <c>ASPNETCORE_URLS</c>: then the app port is the one of the first address (a port of 0 becomes a free
/// port found here, so the number is known to the split), the sites port is <c>PAGES_SITES_PORT</c> or another free port, and both listen on the loopback of this machine only.
/// </summary>
public sealed record ListenPorts(int App, int Sites, bool Loopback)
{
    public static ListenPorts From(IConfiguration configuration)
    {
        var urls = configuration["URLS"];
        if (string.IsNullOrWhiteSpace(urls)) return new(SiteServer.AppPort, SiteServer.Port, false);
        var first = urls.Split(';', StringSplitOptions.RemoveEmptyEntries)[0].Replace("://+", "://localhost").Replace("://*", "://localhost");
        var app = Uri.TryCreate(first, UriKind.Absolute, out var uri) && uri.Port > 0 ? uri.Port : Free([]);
        var sites = int.TryParse(configuration["PAGES_SITES_PORT"], out var chosen) && chosen is > 0 and < 65536 ? chosen : Free([app]);
        return new(app, sites, true);
    }

    /// <summary>A port nobody listens on right now (found by asking the system for one); the small gap until the app binds it is only for a developer's tool.</summary>
    private static int Free(int[] not)
    {
        while (true)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            if (!not.Contains(port)) return port;
        }
    }
}
