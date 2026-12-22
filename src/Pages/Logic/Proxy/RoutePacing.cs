namespace Pages.Proxy;

/// <summary>
/// How many calls this app allows itself: 20 requests and 8 changes in any 60 seconds (the proxy allows 30 and 10 per key), so a backlog after a long pause is
/// paced out instead of sent in a burst. Pure logic: the caller passes the time.
/// </summary>
public sealed class RequestBudget(int requests = 20, int changes = 8)
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly Queue<DateTimeOffset> _all = new(), _changes = new();

    /// <summary>How long until a call of this kind may be sent (zero: now).</summary>
    public TimeSpan WaitFor(bool change, DateTimeOffset now)
    {
        Trim(now);
        var wait = Wait(_all, requests, now);
        return change ? Max(wait, Wait(_changes, changes, now)) : wait;
    }

    public void Record(bool change, DateTimeOffset now)
    {
        Trim(now);
        _all.Enqueue(now);
        if (change) _changes.Enqueue(now);
    }

    private static TimeSpan Wait(Queue<DateTimeOffset> q, int max, DateTimeOffset now) => q.Count < max ? TimeSpan.Zero : q.Peek() + Window - now;
    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
    private void Trim(DateTimeOffset now)
    {
        while (_all.Count > 0 && now - _all.Peek() >= Window) _all.Dequeue();
        while (_changes.Count > 0 && now - _changes.Peek() >= Window) _changes.Dequeue();
    }
}

/// <summary>The times of the job: how often to look while something waits, the idle look, the backoff, what to do with a "later".</summary>
public static class RouteTimes
{
    public static readonly TimeSpan Idle = TimeSpan.FromMinutes(10);

    /// <summary>How long a certificate may be pending before the site counts as having a problem and its owner is told.</summary>
    public static readonly TimeSpan CertPatience = TimeSpan.FromHours(1);

    /// <summary>The time between two looks while something is asked, pending or being removed, counted from when the waiting began: 5 s for a minute, 30 s for ten minutes,
    /// 2 min for the rest of the hour. Null: the hour is over, active looking stops (the idle look goes on; "Check now" asks once more).</summary>
    public static TimeSpan? PollEvery(TimeSpan waiting) =>
        waiting < TimeSpan.FromMinutes(1) ? TimeSpan.FromSeconds(5)
        : waiting < TimeSpan.FromMinutes(11) ? TimeSpan.FromSeconds(30)
        : waiting < TimeSpan.FromMinutes(71) ? TimeSpan.FromMinutes(2)
        : null;

    /// <summary>10 s, 30 s, 1 min, then 5 min, after the 1st, 2nd, 3rd, later failure in a row.</summary>
    public static TimeSpan Backoff(int failures) => failures <= 1 ? TimeSpan.FromSeconds(10) : failures == 2 ? TimeSpan.FromSeconds(30) : failures == 3 ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(5);

    /// <summary>A 429: at least 1 s, at most 5 min; for a delete the proxy's daily limit says one hour, and that is honoured (up to two hours).</summary>
    public static TimeSpan Later(TimeSpan retryAfter, bool delete) =>
        delete ? Clamp(retryAfter, TimeSpan.FromSeconds(1), TimeSpan.FromHours(2)) : Clamp(retryAfter, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(5));

    private static TimeSpan Clamp(TimeSpan v, TimeSpan min, TimeSpan max) => v < min ? min : v > max ? max : v;
}

/// <summary>What the pages show about the client: the last kind of trouble and the time of the last good answer. In memory; the sites' own state is in the database.</summary>
public sealed class ProxyStatus
{
    private readonly object _lock = new();
    private bool _keyRefused, _stopped;
    private DateTimeOffset? _busyUntil, _lastGood, _unreachableSince;

    public sealed record Snapshot(string? Trouble, DateTimeOffset? BusyUntil, DateTimeOffset? LastGood, bool PollStopped);

    public bool KeyRefused { get { lock (_lock) return _keyRefused; } }

    public void Good(DateTimeOffset now) { lock (_lock) { _lastGood = now; _unreachableSince = null; _busyUntil = null; } }
    public void RefuseKey() { lock (_lock) _keyRefused = true; }
    public void Busy(DateTimeOffset until) { lock (_lock) _busyUntil = until; }
    public void Unreachable(DateTimeOffset now) { lock (_lock) _unreachableSince ??= now; }
    public void PollStopped(bool stopped) { lock (_lock) _stopped = stopped; }
    /// <summary>The settings changed (or a test worked): the key may be another one now.</summary>
    public void Reset() { lock (_lock) { _keyRefused = false; _busyUntil = null; _unreachableSince = null; } }

    public Snapshot Read(DateTimeOffset now)
    {
        lock (_lock)
            return new(_keyRefused ? "key" : _unreachableSince is not null ? "unreachable" : _busyUntil > now ? "busy" : null, _busyUntil > now ? _busyUntil : null, _lastGood, _stopped);
    }
}

/// <summary>Wakes the job (a site was published, taken back, renamed, deleted; the settings changed) and carries "look now" and "settings changed" to it.</summary>
public sealed class RouteSignal
{
    private readonly SemaphoreSlim _wake = new(0, 1);
    private int _poll, _config;

    public void Wake() { try { _wake.Release(); } catch (SemaphoreFullException) { /* already awake */ } }
    public void RequestPoll() { Volatile.Write(ref _poll, 1); Wake(); }
    public void ConfigChanged() { Volatile.Write(ref _config, 1); Wake(); }
    public bool TakePoll() => Interlocked.Exchange(ref _poll, 0) == 1;
    public bool TakeConfigChanged() => Interlocked.Exchange(ref _config, 0) == 1;
    public Task<bool> WaitAsync(TimeSpan time, CancellationToken ct) => _wake.WaitAsync(time, ct);
}
