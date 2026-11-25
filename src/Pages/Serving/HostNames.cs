namespace Pages.Serving;

public static class HostNames
{
    /// <summary>The host as compared everywhere: lower case, without port and without a trailing dot. "Blog.Example.com:8081" is "blog.example.com".</summary>
    public static string Normalize(string? host)
    {
        if (string.IsNullOrEmpty(host)) return "";
        var h = host.Trim().ToLowerInvariant();
        if (!h.StartsWith('[') && h.LastIndexOf(':') is var c and >= 0) h = h[..c];
        return h.TrimEnd('.');
    }
}

/// <summary>The pool of connections the sites port uses: its own and small, so that visitors cannot use up the connections the owner's API needs.</summary>
public sealed record SitesDb(Npgsql.NpgsqlDataSource Data)
{
    public const int MaxConnections = 10;

    public static SitesDb Create(string connectionString, string? passwordFile) =>
        new(Base.Data.Database.Create(new Npgsql.NpgsqlConnectionStringBuilder(connectionString) { MaxPoolSize = MaxConnections, Pooling = true }.ConnectionString, passwordFile));
}

/// <summary>
/// A simple limit on the sites port: at most <see cref="Max"/> requests at the same time, the rest are told to come back (503). A limit per address would
/// need the real address of the visitor, which only the proxy in front knows; flood protection by address is the proxy's job (the proxy app), this
/// only keeps a flood from taking the whole process.
/// </summary>
public sealed class SitesLimiter(int max = 64)
{
    private int _active;
    public int Max { get; } = max;
    public bool TryEnter()
    {
        if (Interlocked.Increment(ref _active) <= Max) return true;
        Interlocked.Decrement(ref _active);
        return false;
    }
    public void Exit() => Interlocked.Decrement(ref _active);
}
