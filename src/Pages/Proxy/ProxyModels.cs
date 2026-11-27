namespace Pages.Proxy;

/// <summary>The certificate part of a route's state at the proxy: <c>valid</c>, <c>pending</c> or <c>expired</c>.</summary>
public sealed record ProxyCertificate(string State, DateTimeOffset? NotAfter);

/// <summary>What the proxy app says about one host (its answer object).</summary>
public sealed record ProxyRoute(string Host, bool Protected, string State, string? Reason, DateTimeOffset? Since, ProxyCertificate? Certificate);

/// <summary>The public part of this app's grant at the proxy.</summary>
public sealed record ProxyGrant(string Name, string Label, string Mode, string[] Domains, string[] Patterns, bool AnyName, int Max, int Used, int NewNamesPerDay, bool Enabled);

public enum ProxyOutcome { Ok, Unauthorized, RateLimited, Unreachable, Invalid }

/// <summary>
/// The answer of one call: a value, or one of the four kinds of trouble. A refusal of the proxy is an ordinary value (state <c>refused</c>), not trouble.
/// <c>Reason</c> is only set for <see cref="ProxyOutcome.Invalid"/> (a code the proxy sent with its 400).
/// </summary>
public sealed record ProxyReply<T>(ProxyOutcome Outcome, T? Value = default, TimeSpan RetryAfter = default, string? Reason = null)
{
    public bool Ok => Outcome == ProxyOutcome.Ok;
    public static ProxyReply<T> Of(T? value) => new(ProxyOutcome.Ok, value);
}

/// <summary>The calls of the proxy app's door (<c>/api/apps/v1</c>). One class speaks HTTP, a stand-in speaks it in tests.</summary>
public interface IProxyClient
{
    /// <summary>Asks for the host, public (this app's grant is public; <c>protected</c> is always false). Idempotent.</summary>
    Task<ProxyReply<ProxyRoute?>> PutAsync(string host, CancellationToken ct);
    /// <summary>One host: null when it is not this app's or is gone (404).</summary>
    Task<ProxyReply<ProxyRoute?>> GetAsync(string host, CancellationToken ct);
    /// <summary>Every route this app holds, in one request.</summary>
    Task<ProxyReply<IReadOnlyList<ProxyRoute>>> ListAsync(CancellationToken ct);
    /// <summary>Removes the host: the route with state <c>removing</c> (202), or null when it was already gone (204, 404).</summary>
    Task<ProxyReply<ProxyRoute?>> DeleteAsync(string host, CancellationToken ct);
    Task<ProxyReply<ProxyGrant>> GrantAsync(CancellationToken ct);
}
