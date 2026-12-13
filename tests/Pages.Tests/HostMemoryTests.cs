using Pages.Serving;

namespace Pages.Tests;

/// <summary>The short memories of the sites directory: expiry, one read at a time, and no flush by unknown names.</summary>
public sealed class HostMemoryTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(5);

    [Fact]
    public void An_entry_is_answered_until_it_expires()
    {
        var clock = new Clock();
        var memory = new HostMemory<bool>(clock, Ttl, 10);
        memory.Put("blog.example.com", true, miss: false);
        Assert.True(memory.TryGet("blog.example.com", out var v) && v);
        clock.Now += Ttl + TimeSpan.FromMilliseconds(1);
        Assert.False(memory.TryGet("blog.example.com", out _));
    }

    [Fact]
    public void Unknown_names_do_not_push_out_a_hit_and_are_not_stored_while_full()
    {
        var clock = new Clock();
        var memory = new HostMemory<string?>(clock, Ttl, SiteDirectory.MaxCached);
        memory.Put("blog.example.com", "site", miss: false);
        for (var i = 0; i <= SiteDirectory.MaxCached + 5; i++) memory.Put($"x{i}.example.com", null, miss: true);
        Assert.True(memory.TryGet("blog.example.com", out var site));
        Assert.Equal("site", site);
        Assert.True(memory.Count <= SiteDirectory.MaxCached);
    }

    [Fact]
    public void A_memory_full_of_hits_stores_nothing_new_and_keeps_all_hits()
    {
        var memory = new HostMemory<string?>(new Clock(), Ttl, 3);
        foreach (var n in new[] { "a", "b", "c" }) memory.Put(n, n, miss: false);
        memory.Put("d", null, miss: true);
        memory.Put("e", "e", miss: false);
        Assert.Equal(3, memory.Count);
        Assert.True(memory.TryGet("a", out _) && memory.TryGet("b", out _) && memory.TryGet("c", out _));
        Assert.False(memory.TryGet("d", out _));
    }

    [Fact]
    public void Expired_entries_make_room_when_full()
    {
        var clock = new Clock();
        var memory = new HostMemory<string?>(clock, Ttl, 2);
        memory.Put("a", "a", miss: false); memory.Put("b", "b", miss: false);
        clock.Now += Ttl + TimeSpan.FromSeconds(1);
        memory.Put("c", "c", miss: false);
        Assert.True(memory.TryGet("c", out _));
        Assert.Equal(1, memory.Count);
    }

    [Fact]
    public async Task Fifty_parallel_callers_after_expiry_cause_one_read()
    {
        var clock = new Clock();
        var flight = new SingleFlight<string>(clock, Ttl);
        var reads = 0;
        var gate = new TaskCompletionSource();
        async Task<string> Load() { Interlocked.Increment(ref reads); await gate.Task; return "v" + reads; }

        var first = flight.GetAsync(Load);                       // nothing yet: everyone waits for the one read
        var many = Enumerable.Range(0, 50).Select(_ => flight.GetAsync(Load)).ToList();
        gate.SetResult();
        Assert.All(await Task.WhenAll(many.Append(first)), v => Assert.Equal("v1", v));
        Assert.Equal(1, reads);

        Assert.Equal("v1", await flight.GetAsync(Load));         // inside the ttl: no read
        Assert.Equal(1, reads);

        clock.Now += Ttl + TimeSpan.FromSeconds(1);
        var again = new TaskCompletionSource();
        async Task<string> Slow() { Interlocked.Increment(ref reads); await again.Task; return "v2"; }
        var callers = Enumerable.Range(0, 50).Select(_ => flight.GetAsync(Slow)).ToList();
        Assert.All(await Task.WhenAll(callers), v => Assert.Equal("v1", v));   // the old value while the one refresh runs
        again.SetResult();
        for (var i = 0; i < 200 && Volatile.Read(ref reads) < 2; i++) await Task.Delay(10);   // the refresh runs on the pool: wait for it to start
        Assert.Equal(2, reads);
        for (var i = 0; i < 200 && await flight.GetAsync(Load) != "v2"; i++) await Task.Delay(10);
        Assert.Equal("v2", await flight.GetAsync(Load));
        Assert.Equal(2, reads);
    }

    [Fact]
    public async Task Reset_drops_the_value_and_the_result_of_a_running_read()
    {
        var flight = new SingleFlight<string>(new Clock(), Ttl);
        var gate = new TaskCompletionSource();
        var slow = flight.GetAsync(async () => { await gate.Task; return "old"; });
        flight.Reset();
        Assert.Equal("new", await flight.GetAsync(() => Task.FromResult("new")));
        gate.SetResult();
        Assert.Equal("old", await slow);                          // its caller still gets it, but it is not kept
        Assert.Equal("new", await flight.GetAsync(() => Task.FromResult("other")));
    }
}
