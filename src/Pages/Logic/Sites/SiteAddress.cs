namespace Pages.Sites;

/// <summary>The address a person opens to see a published site. Pure logic, tested through the site page.</summary>
public static class SiteAddress
{
    /// <summary>
    /// https, except http for a host of a local test: a name under <c>localhost</c> or a host with a port (a proxy in front of a real site answers on the default port of https). The path is the root of the host.
    /// </summary>
    public static string Url(string host)
    {
        var name = host.Contains(':') ? host[..host.LastIndexOf(':')] : host;
        var local = host.Contains(':') || name == "localhost" || name.EndsWith(".localhost", StringComparison.Ordinal);
        return (local ? "http://" : "https://") + host + "/";
    }
}
