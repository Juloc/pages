using System.Collections.Concurrent;

namespace Pages.Serving;

/// <summary>
/// A short memory of answers by host name. Hits (a real site, a refused host) are bounded by the number of sites; misses are what a flood of unknown
/// names makes. When the memory is full, expired entries and misses are dropped, never the hits, and no new miss is stored while it is still full.
/// </summary>
public sealed class HostMemory<T>(TimeProvider clock, TimeSpan ttl, int max)
{
    private readonly ConcurrentDictionary<string, (DateTimeOffset Until, T Value, bool Miss)> _items = new();

    public int Count => _items.Count;

    public bool TryGet(string host, out T value)
    {
        if (_items.TryGetValue(host, out var e) && e.Until > clock.GetUtcNow()) { value = e.Value; return true; }
        value = default!;
        return false;
    }

    public void Put(string host, T value, bool miss)
    {
        if (_items.Count >= max && !_items.ContainsKey(host))
        {
            var now = clock.GetUtcNow();
            foreach (var (key, e) in _items)
                if (e.Miss || e.Until <= now) _items.TryRemove(key, out _);
            if (miss || _items.Count >= max) return;
        }
        _items[host] = (clock.GetUtcNow() + ttl, value, miss);
    }

    public void Clear() => _items.Clear();
}

/// <summary>
/// One value that is read from a slow source at most once at a time and kept for <c>ttl</c>. A caller that finds it expired while a read runs gets the
/// old value; with no old value it waits for the one read. <see cref="Reset"/> drops the value and the running read (its result is not kept).
/// </summary>
public sealed class SingleFlight<T>(TimeProvider clock, TimeSpan ttl) where T : class
{
    private readonly object _gate = new();
    private T? _value;
    private DateTimeOffset _until;
    private Task<T>? _flight;
    private int _version;

    public void Reset() { lock (_gate) { _version++; _value = null; _flight = null; } }

    public Task<T> GetAsync(Func<Task<T>> load)
    {
        lock (_gate)
        {
            if (_value is { } fresh && _until > clock.GetUtcNow()) return Task.FromResult(fresh);
            _flight ??= Start(load);
            return _value is { } old ? Task.FromResult(old) : _flight;
        }
    }

    private Task<T> Start(Func<Task<T>> load)
    {
        var version = _version;
        return Task.Run(async () =>
        {
            try
            {
                var result = await load();
                lock (_gate) { if (version == _version) { _value = result; _until = clock.GetUtcNow() + ttl; } }
                return result;
            }
            finally { lock (_gate) { if (version == _version) _flight = null; } }
        });
    }
}
