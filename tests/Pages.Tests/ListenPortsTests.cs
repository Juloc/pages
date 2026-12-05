using Microsoft.Extensions.Configuration;
using Pages.Serving;

namespace Pages.Tests;

public sealed class ListenPortsTests
{
    private static ListenPorts Of(params (string, string?)[] values) =>
        ListenPorts.From(new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Item1, v.Item2))).Build());

    [Fact]
    public void Without_a_tool_the_ports_are_the_two_of_production_bound_on_every_address()
    {
        Assert.Equal(new ListenPorts(8080, 8081, false), Of());
        Assert.Equal(new ListenPorts(8080, 8081, false), Of(("URLS", "  ")));
    }

    [Fact]
    public void A_tool_that_sets_the_address_gets_ports_of_its_own_on_the_loopback_and_the_two_never_meet()
    {
        var a = Of(("URLS", "http://127.0.0.1:0"));
        Assert.True(a.Loopback);
        Assert.True(a.App > 0 && a.Sites > 0);
        Assert.NotEqual(a.App, a.Sites);
        var b = Of(("URLS", "http://localhost:5123"), ("PAGES_SITES_PORT", "5124"));
        Assert.Equal(new ListenPorts(5123, 5124, true), b);
        // a sites port that is no port is not taken
        Assert.NotEqual(0, Of(("URLS", "http://127.0.0.1:0"), ("PAGES_SITES_PORT", "banana")).Sites);
    }
}
