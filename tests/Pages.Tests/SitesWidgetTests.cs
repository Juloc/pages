using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Pages.Proxy;

namespace Pages.Tests;

/// <summary>The widget "Seiten" (SHELL-04): told in /api/about, both sizes with sites, with problems and without any site, one person's sites only, and the part's budget.</summary>
public class SitesWidgetTests
{
    private static async Task<(HttpResponseMessage Response, string Html)> Ask(AppKit kit, string session, string size)
    {
        var request = kit.Get("/widgets/sites?size=" + size, session);
        request.Headers.Add("Accept", "text/html");
        var response = await kit.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (response, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
    }

    private static async Task<string> Widget(AppKit kit, string session, string size) => (await Ask(kit, session, size)).Html;

    private static async Task Exec(AppKit kit, string sql, params object[] args)
    {
        await using var cmd = kit.App.Services.GetRequiredService<NpgsqlDataSource>().CreateCommand(sql);
        foreach (var a in args) cmd.Parameters.Add(new NpgsqlParameter { Value = a });
        await cmd.ExecuteNonQueryAsync();
    }

    private static Task ProxyOn(AppKit kit) => Exec(kit,
        $"insert into instance_settings (key, value) values ('{ProxySettingsStore.UrlKey}', '\"http://proxy.test\"'), ('{ProxySettingsStore.KeyKey}', '\"x\"'), ('{ProxySettingsStore.EnabledKey}', 'true')");

    /// <summary>A site of the person, changed <paramref name="days"/> days ago; a certificate pending since <paramref name="certMinutes"/> minutes.</summary>
    private static Task Site(AppKit kit, Guid person, string name, int days, string state = "published", string route = "active", int? certMinutes = null) => Exec(kit,
        "insert into sites (id, user_id, name, state, route_state, route_want, updated_at, route_cert_since) values (gen_random_uuid(), $1, $2, $3, $4, 'present', now() - make_interval(days => $5), now() - make_interval(mins => $6))",
        person, name, state, route, days, (object?)certMinutes ?? DBNull.Value);

    [Fact]
    public async Task The_widget_is_listed_in_about_with_its_two_sizes_and_both_names()
    {
        await using var kit = await AppKit.StartAsync(background: false);
        var about = JsonDocument.Parse(await kit.Client.GetStringAsync("/api/about")).RootElement;
        var w = Assert.Single(about.GetProperty("widgets").EnumerateArray());
        Assert.Equal("sites", w.GetProperty("id").GetString());
        Assert.Equal("/widgets/sites", w.GetProperty("path").GetString());
        Assert.Equal(["1x1", "2x1"], w.GetProperty("sizes").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal("Seiten", w.GetProperty("name").GetProperty("de").GetString());
        Assert.Equal("Sites", w.GetProperty("name").GetProperty("en").GetString());
    }

    [Fact]
    public async Task Without_a_site_both_sizes_say_so_quietly_and_lead_to_pages()
    {
        await using var kit = await AppKit.StartAsync(background: false);
        var (_, session) = await kit.AddPersonAsync("Empty", "admin");
        foreach (var size in new[] { "1x1", "2x1" })
        {
            var html = await Widget(kit, session, size);
            Assert.Contains("wg-s-" + size, html);
            Assert.Contains("Noch keine Seite", html);
            Assert.Contains("<a class=\"wg-link\" href=\"/\" target=\"_blank\"", html);
        }
    }

    [Fact]
    public async Task The_small_size_counts_the_sites_online_and_the_problems()
    {
        await using var kit = await AppKit.StartAsync(background: false);
        var (id, session) = await kit.AddPersonAsync("Counter", "admin");
        await Site(kit, id, "fine", 1);
        await Site(kit, id, "draft", 2, state: "draft", route: "none");
        var small = await Widget(kit, session, "1x1");
        Assert.Contains("<b>1</b><span>Seite online</span>", small);
        Assert.DoesNotContain("Problem", small);

        await Site(kit, id, "refused", 3, route: "refused");
        await Site(kit, id, "missing", 4, route: "none");
        await Site(kit, id, "young", 5, route: "cert_pending", certMinutes: 59);
        await Site(kit, id, "hanging", 6, route: "cert_pending", certMinutes: 61);
        // without the proxy app a published site is just online
        Assert.DoesNotContain("Problem", await Widget(kit, session, "1x1"));
        await ProxyOn(kit);
        small = await Widget(kit, session, "1x1");
        Assert.Contains("<b>5</b><span>Seiten online</span>", small);
        Assert.Contains("3 Probleme", small);
    }

    [Fact]
    public async Task The_wide_size_shows_the_three_changed_last_each_with_its_badge_and_its_address_in_pages()
    {
        await using var kit = await AppKit.StartAsync(background: false);
        var (id, session) = await kit.AddPersonAsync("Wide", "admin");
        await ProxyOn(kit);
        await Site(kit, id, "newest", 1, route: "cert_pending", certMinutes: 61);
        await Site(kit, id, "second", 2, route: "refused");
        await Site(kit, id, "third", 3, state: "draft", route: "none");
        await Site(kit, id, "oldest", 4);
        var wide = await Widget(kit, session, "2x1");
        Assert.DoesNotContain("oldest", wide);
        Assert.Equal(["newest", "second", "third"], Regex.Matches(wide, "<span class=\"g rn\">([^<]+)</span>").Select(m => m.Groups[1].Value));
        Assert.Contains("Zertifikat fehlt", wide);
        Assert.Contains("Online, Route fehlt", wide);
        Assert.Contains("Entwurf", wide);
        Assert.Equal(3, Regex.Matches(wide, "<a class=\"line dd media-link\" href=\"/sites/[0-9a-f-]{36}\" target=\"_blank\"").Count);
        Assert.Contains("class=\"media-link rm\" href=\"/\" target=\"_blank\"", wide);
    }

    [Fact]
    public async Task Another_persons_sites_never_show()
    {
        await using var kit = await AppKit.StartAsync(background: false);
        var (a, sessionA) = await kit.AddPersonAsync("Person A", "admin");
        var (_, sessionB) = await kit.AddPersonAsync("Person B", "admin");
        await ProxyOn(kit);
        await Site(kit, a, "secret-of-a", 1, route: "refused");
        foreach (var size in new[] { "1x1", "2x1" })
        {
            var html = await Widget(kit, sessionB, size);
            Assert.Contains("Noch keine Seite", html);
            Assert.DoesNotContain("secret-of-a", html);
        }
        Assert.Contains("secret-of-a", await Widget(kit, sessionA, "2x1"));
    }

    [Fact]
    public async Task The_widget_keeps_the_budget_of_a_part()
    {
        await using var kit = await AppKit.StartAsync(background: false);
        var (id, session) = await kit.AddPersonAsync("Budget", "admin");
        await Site(kit, id, "one", 1);
        foreach (var size in new[] { "1x1", "2x1" })
        {
            var (response, _) = await Ask(kit, session, size);
            var counts = Regex.Match(response.Headers.GetValues("X-Base-Counts").Single(), @"calls=(\d+), trips=(\d+), statements=(\d+), bytes=(\d+)");
            Assert.True(counts.Success);
            Assert.True(int.Parse(counts.Groups[1].Value) <= 1, "calls: " + counts.Groups[1].Value);
            Assert.True(int.Parse(counts.Groups[2].Value) <= 3, "trips: " + counts.Groups[2].Value);
            Assert.True(int.Parse(counts.Groups[4].Value) <= 100_000, "bytes: " + counts.Groups[4].Value);
        }
    }
}
