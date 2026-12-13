using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Pages.Serving;

namespace Pages.Proxy;

/// <summary>
/// The calls of the proxy app over HTTP. Ten seconds for each call, no redirects (the key is only ever sent to the address that was saved), an answer is read up to
/// 64 KB (the list of routes up to 1 MB). The key goes into one header and nowhere else: not into a log line, not into an exception text, not into an answer.
/// </summary>
public sealed class HttpProxyClient(HttpClient http, IProxyConfigSource config, ILogger<HttpProxyClient> log, TimeProvider? timeProvider = null) : IProxyClient
{
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;          // CODE-05: the time comes from a TimeProvider
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    public const int MaxBody = 64 * 1024;
    /// <summary>The list holds every route of this app, so it may be larger than the other answers.</summary>
    public const int MaxListBody = 1024 * 1024;
    private static readonly TimeSpan DefaultRetry = TimeSpan.FromSeconds(60);

    /// <summary>What one call came back with, before the caller reads it as a route, a list or a grant.</summary>
    private sealed record Raw(ProxyOutcome Outcome, int Status, JsonElement? Json, TimeSpan RetryAfter, string? Reason);

    public async Task<ProxyReply<ProxyRoute?>> PutAsync(string host, CancellationToken ct)
    {
        if (!IsAskable(host)) return new(ProxyOutcome.Invalid, Reason: "invalid_host");
        var raw = await SendAsync(HttpMethod.Put, "routes/" + host, "{\"protected\":false}", ct);
        if (raw.Outcome != ProxyOutcome.Ok) return Trouble<ProxyRoute?>(raw);
        return ParseRoute(raw.Json) is { } route ? ProxyReply<ProxyRoute?>.Of(route) : Bad<ProxyRoute?>("put");
    }

    public async Task<ProxyReply<IReadOnlyList<ProxyRoute>>> ListAsync(CancellationToken ct)
    {
        var raw = await SendAsync(HttpMethod.Get, "routes", null, ct, MaxListBody);
        if (raw.Outcome != ProxyOutcome.Ok) return Trouble<IReadOnlyList<ProxyRoute>>(raw);
        // the proxy app answers {"items": [...]}; a bare array or {"routes": [...]} is taken too
        JsonElement? array = raw.Json is { ValueKind: JsonValueKind.Array } a ? a : null;
        if (array is null && raw.Json is { ValueKind: JsonValueKind.Object } o)
            foreach (var name in new[] { "items", "routes" })
                if (o.TryGetProperty(name, out var r) && r.ValueKind == JsonValueKind.Array) { array = r; break; }
        if (array is null) return Bad<IReadOnlyList<ProxyRoute>>("list");
        var routes = new List<ProxyRoute>();
        foreach (var item in array.Value.EnumerateArray()) if (ParseRoute(item) is { } route) routes.Add(route);
        return ProxyReply<IReadOnlyList<ProxyRoute>>.Of(routes);
    }

    public async Task<ProxyReply<ProxyRoute?>> DeleteAsync(string host, CancellationToken ct)
    {
        if (!IsAskable(host)) return new(ProxyOutcome.Invalid, Reason: "invalid_host");
        var raw = await SendAsync(HttpMethod.Delete, "routes/" + host, null, ct);
        if (raw.Outcome != ProxyOutcome.Ok) return Trouble<ProxyRoute?>(raw);
        if (raw.Status is 204 or 404) return ProxyReply<ProxyRoute?>.Of(null);
        // 202: the removal is pending; a body that cannot be read does not matter
        return ProxyReply<ProxyRoute?>.Of(ParseRoute(raw.Json) ?? new ProxyRoute(host, false, "removing", null, null, null));
    }

    public async Task<ProxyReply<ProxyGrant>> GrantAsync(CancellationToken ct)
    {
        var raw = await SendAsync(HttpMethod.Get, "grant", null, ct);
        if (raw.Outcome != ProxyOutcome.Ok) return Trouble<ProxyGrant>(raw);
        if (raw.Json is not { ValueKind: JsonValueKind.Object } g) return Bad<ProxyGrant>("grant");
        return ProxyReply<ProxyGrant>.Of(new ProxyGrant(Str(g, "name") ?? "", Str(g, "label") ?? "", Str(g, "mode") ?? "", Strings(g, "domains"), Strings(g, "patterns"),
            Bool(g, "anyName"), Int(g, "max"), Int(g, "used"), Int(g, "newNamesPerDay"), g.TryGetProperty("enabled", out var e) ? e.ValueKind != JsonValueKind.False : true));
    }

    /// <summary>A host that is asked for: lower case labels, no port. A host with a port (the machine's own tests) is never sent.</summary>
    public static bool IsAskable(string host) => host.Length is > 0 and <= 253 && !host.Contains(':') && host.Contains('.') && SitesSettings.IsHost(host);

    private static ProxyReply<T> Trouble<T>(Raw raw) => new(raw.Outcome, default, raw.RetryAfter, raw.Reason);
    private ProxyReply<T> Bad<T>(string what)
    {
        log.LogWarning("The proxy answered {What} in a form that cannot be read", what);
        return new(ProxyOutcome.Unreachable);
    }

    private async Task<Raw> SendAsync(HttpMethod method, string path, string? body, CancellationToken ct, int maxBody = MaxBody)
    {
        var cfg = await config.GetAsync(ct);
        if (!cfg.Complete) return new(ProxyOutcome.Invalid, 0, null, default, "not_configured");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        try
        {
            using var req = new HttpRequestMessage(method, new Uri(cfg.Url!.TrimEnd('/') + "/" + path));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.Key);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            if (body is not null) req.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var status = (int)res.StatusCode;
            switch (status)
            {
                case 401: return new(ProxyOutcome.Unauthorized, status, null, default, null);
                case 429: return new(ProxyOutcome.RateLimited, status, null, RetryAfter(res), null);
            }
            var (json, tooLarge) = await ReadAsync(res, maxBody, limit.Token);
            if (tooLarge) { log.LogWarning("The proxy answered with a body over {Max} bytes", maxBody); return new(ProxyOutcome.TooLarge, status, null, default, null); }
            if (status == 400) return new(ProxyOutcome.Invalid, status, json, default, json is { ValueKind: JsonValueKind.Object } o ? Str(o, "reason") : null);
            if (status is 200 or 201 or 202 or 204 || (status == 404 && method != HttpMethod.Put)) return new(ProxyOutcome.Ok, status, json, default, null);
            return new(ProxyOutcome.Unreachable, status, null, default, null);          // 5xx, a redirect, anything we do not know
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException or UriFormatException or InvalidOperationException)
        {
            if (ct.IsCancellationRequested) throw;
            // only the kind of trouble is logged: an exception's text can hold the address, and the key never leaves the header
            log.LogWarning("The proxy cannot be reached ({Kind})", e.GetType().Name);
            return new(ProxyOutcome.Unreachable, 0, null, default, null);
        }
    }

    /// <summary>The body as JSON, read up to <paramref name="max"/> bytes; null when empty or not JSON (the caller decides what that means), and <c>tooLarge</c> when it is longer.</summary>
    private static async Task<(JsonElement? Json, bool TooLarge)> ReadAsync(HttpResponseMessage res, int max, CancellationToken ct)
    {
        await using var stream = await res.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[max + 1];
        var n = 0;
        while (n < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(n), ct);
            if (read == 0) break;
            n += read;
        }
        if (n > max) return (null, true);
        if (n == 0) return (null, false);
        try { return (JsonDocument.Parse(buffer.AsMemory(0, n)).RootElement.Clone(), false); }
        catch (JsonException) { return (null, false); }
    }

    private TimeSpan RetryAfter(HttpResponseMessage res) =>
        res.Headers.RetryAfter?.Delta is { } d && d > TimeSpan.Zero ? d
        : res.Headers.RetryAfter?.Date is { } at && at - clock.GetUtcNow() is var left && left > TimeSpan.Zero ? left : DefaultRetry;

    internal static ProxyRoute? ParseRoute(JsonElement? json)
    {
        if (json is not { ValueKind: JsonValueKind.Object } o || Str(o, "host") is not { Length: > 0 } host || Str(o, "state") is not { Length: > 0 } state) return null;
        ProxyCertificate? cert = null;
        if (o.TryGetProperty("certificate", out var c) && c.ValueKind == JsonValueKind.Object) cert = new ProxyCertificate(Str(c, "state") ?? "pending", Time(c, "notAfter"));
        return new ProxyRoute(host, Bool(o, "protected"), state, Str(o, "reason"), Time(o, "since"), cert);
    }

    private static string? Str(JsonElement o, string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static bool Bool(JsonElement o, string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    private static int Int(JsonElement o, string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : 0;
    private static DateTimeOffset? Time(JsonElement o, string name) => Str(o, name) is { } s && DateTimeOffset.TryParse(s, null, System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? t : null;
    private static string[] Strings(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToArray() : [];
}
