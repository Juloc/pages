using System.Net;
using System.Text;
using System.Text.Json;
using Pages.Proxy;

namespace Pages.Tests;

/// <summary>A request the stand-in saw: what the client sent, with the header and the body as they were.</summary>
public sealed record Seen(string Method, string Path, string? Authorization, string? Body, string Authority = "");

/// <summary>
/// The proxy app's door as a stand-in: an in-memory HTTP handler that speaks the contract of section 11 of the proxy app's ARCHITECTURE.md (paths, bodies, the states, the
/// reasons, 201/202/204, 429 with Retry-After). It holds routes with a state that moves on only when the test says so (<see cref="Advance"/>), and it can be told
/// to answer something else once (<see cref="Script"/>) or always (<see cref="Always"/>).
/// </summary>
public sealed class FakeProxy : HttpMessageHandler
{
    public const string Door = "/api/apps/v1";
    public const string Address = "http://proxy.test" + Door;
    public const string Key = "cdy_0123456789_s3cretsecretsecretsecret";

    public sealed class Held(string host) { public string Host = host; public string State = "asked"; public string? Reason; public DateTimeOffset Since = DateTimeOffset.UtcNow; public bool Cert; }

    public List<Seen> Requests { get; } = [];
    public Dictionary<string, Held> Routes { get; } = new(StringComparer.Ordinal);
    /// <summary>Hosts that are refused with this reason when asked (200 with state refused).</summary>
    public Dictionary<string, string> Refuse { get; } = new(StringComparer.Ordinal);
    /// <summary>Foreign routes the list shows although this app never asked (they are not ours; the client must not touch them).</summary>
    public List<string> Foreign { get; } = [];
    public int Max = 5;
    private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _script = new();
    /// <summary>Answers every request with this, until it is cleared.</summary>
    public Func<HttpRequestMessage, HttpResponseMessage>? Always { get; set; }
    /// <summary>Every DELETE answers 429 with this many seconds (the daily limit).</summary>
    public int? DeleteLimit { get; set; }
    /// <summary>The list answers a body over the list cap (the app holds very many routes).</summary>
    public bool OversizedList { get; set; }
    /// <summary>Runs inside every request, before it is answered (method, path): something that happens at the app while the call is under way.</summary>
    public Action<string, string>? During { get; set; }

    public int Count(string method) => Requests.Count(r => r.Method == method);
    public void Script(Func<HttpRequestMessage, HttpResponseMessage> next) => _script.Enqueue(next);
    public static HttpResponseMessage Status(int code, int? retryAfter = null)
    {
        var r = new HttpResponseMessage((HttpStatusCode)code);
        if (retryAfter is { } s) r.Headers.TryAddWithoutValidation("Retry-After", s.ToString());
        return r;
    }

    /// <summary>One step of the proxy's own life: asked becomes cert_pending, cert_pending becomes active, a removal goes.</summary>
    public void Advance()
    {
        foreach (var h in Routes.Values.ToList())
        {
            if (h.State == "removing") Routes.Remove(h.Host);
            else if (h.State == "asked") h.State = "cert_pending";
            else if (h.State == "cert_pending") { h.State = "active"; h.Cert = true; }
        }
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content?.ReadAsStringAsync(ct).Result;
        var path = request.RequestUri!.AbsolutePath;
        Requests.Add(new Seen(request.Method.Method, path, request.Headers.Authorization?.ToString(), body, request.RequestUri.Authority));
        During?.Invoke(request.Method.Method, path);
        if (_script.Count > 0) return Task.FromResult(_script.Dequeue()(request));
        if (Always is not null) return Task.FromResult(Always(request));
        return Task.FromResult(Handle(request, path, body));
    }

    private HttpResponseMessage Handle(HttpRequestMessage request, string path, string? body)
    {
        if (request.Headers.Authorization?.ToString() != "Bearer " + Key) return Status(401);
        var rest = path[Door.Length..];
        if (rest == "/grant") return Json(200, new { name = "pages", label = "Pages", mode = "public", domains = new[] { "example.com" }, patterns = Array.Empty<string>(), anyName = true, max = Max, used = Routes.Count, newNamesPerDay = 20, enabled = true });
        if (rest == "/routes" && request.Method == HttpMethod.Get && OversizedList)
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"items\":[" + new string(' ', HttpProxyClient.MaxListBody) + "]}", System.Text.Encoding.UTF8, "application/json") };
        if (rest == "/routes" && request.Method == HttpMethod.Get)
            // the real proxy app (0.2 and later) answers the list as {"items": [...]}
            return Json(200, new { items = Routes.Values.Select(Answer).Concat(Foreign.Select(f => (object)new { host = f, @protected = false, state = "active", since = DateTimeOffset.UtcNow, certificate = new { state = "valid", notAfter = DateTimeOffset.UtcNow.AddDays(60) } })).ToArray() });
        if (!rest.StartsWith("/routes/")) return Status(404);
        var host = rest["/routes/".Length..];
        Routes.TryGetValue(host, out var held);
        if (request.Method == HttpMethod.Put)
        {
            if (body != "{\"protected\":false}") return Status(400);
            if (held is not null) return Json(200, Answer(held));
            if (Refuse.TryGetValue(host, out var reason)) return Json(200, new { host, @protected = false, state = "refused", reason, since = DateTimeOffset.UtcNow });
            if (Routes.Count >= Max) return Json(200, new { host, @protected = false, state = "refused", reason = "limit_reached", since = DateTimeOffset.UtcNow });
            held = Routes[host] = new Held(host);
            return Json(201, Answer(held));
        }
        if (request.Method == HttpMethod.Get) return held is null ? Status(404) : Json(200, Answer(held));
        if (request.Method == HttpMethod.Delete)
        {
            if (DeleteLimit is { } s) return Status(429, s);
            if (held is null) return Status(204);
            held.State = "removing";
            return Json(202, Answer(held));
        }
        return Status(405);
    }

    private static object Answer(Held h) => new { host = h.Host, @protected = false, state = h.State, reason = h.Reason, since = h.Since, certificate = new { state = h.Cert ? "valid" : "pending", notAfter = h.Cert ? DateTimeOffset.UtcNow.AddDays(60) : (DateTimeOffset?)null } };

    private static HttpResponseMessage Json(int code, object value) => new((HttpStatusCode)code) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };

    public HttpProxyClient Client(IProxyConfigSource config) => new(new HttpClient(this), config, Microsoft.Extensions.Logging.Abstractions.NullLogger<HttpProxyClient>.Instance);
}

public sealed class FakeConfig(ProxyConfig config) : IProxyConfigSource
{
    public ProxyConfig Value { get; set; } = config;
    public Task<ProxyConfig> GetAsync(CancellationToken ct = default) => Task.FromResult(Value);
    public static FakeConfig Active() => new(new ProxyConfig(FakeProxy.Address, FakeProxy.Key, true));
}
