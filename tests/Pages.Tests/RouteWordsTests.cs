using Base.Ui;
using Pages.Sites;

namespace Pages.Tests;

/// <summary>
/// The words of a route: every state and every reason of the proxy app's contract has a text in both languages (I18N-01). A reason shows only when the proxy refuses,
/// so a missing text would stop the site page exactly then and no other test would see it. (The 0.x test read the i18n files of the old script; this one asks the page's own words.)
/// </summary>
public sealed class RouteWordsTests
{
    private static readonly string[] States = ["none", "asked", "cert_pending", "active", "refused", "removing"];
    private static readonly string[] Reasons = ["not_in_grant", "name_not_allowed", "name_unavailable", "invalid_host", "mode_not_allowed", "limit_reached", "grant_disabled", "domain_disabled", "removed_by_owner", "apply_failed", "blocked_by_drift"];
    private static readonly string[] Others = ["sites.route.ask", "sites.route.check", "sites.route.trouble.busy", "sites.route.trouble.busy_soon", "sites.route.trouble.key", "sites.route.trouble.unreachable", "sites.route.trouble.unreachable_never", "sites.route.trouble.stopped"];

    private static string TextFile(string language)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Pages.slnx"))) dir = Path.GetDirectoryName(dir);
        return File.ReadAllText(Path.Combine(dir!, "src", "Pages", "Texts", language + ".txt"));
    }

    [Fact]
    public void Every_state_and_every_reason_of_the_contract_has_a_chip_a_line_and_a_text_in_german_and_english()
    {
        var sets = Texts.Load(typeof(PagesHost).Assembly);
        var needed = States.SelectMany(s => s == "none" ? new[] { RouteWords.ChipKey(s) } : new[] { RouteWords.ChipKey(s), RouteWords.LineKey(s) }).Concat(Reasons.Select(RouteWords.ReasonKey)).Append(RouteWords.ReasonKey("a code of tomorrow")).Concat(Others).ToList();
        Assert.All(Texts.Languages, l => Assert.All(needed, k => Assert.True(sets[l].Has(k), $"no text '{k}' in '{l}'")));
        // every state and every reason has words of its own: none falls back to the text of another
        Assert.Equal(States.Length, States.Select(RouteWords.ChipKey).Distinct().Count());
        Assert.Equal(States.Length - 1, States.Where(s => s != "none").Select(RouteWords.LineKey).Distinct().Count());     // "none" has a chip but no line: the details say what to do instead
        Assert.Equal(Reasons.Length, Reasons.Select(RouteWords.ReasonKey).Distinct().Count());
        Assert.All(Reasons, r => Assert.NotEqual("sites.route.reason.unknown", RouteWords.ReasonKey(r)));
        Assert.Equal("sites.route.reason.unknown", RouteWords.ReasonKey(null));
        // the old names for "name not free" show the same text
        Assert.All(new[] { "host_taken", "name_taken", "name_reserved" }, a => Assert.Equal("sites.route.reason.name_unavailable", RouteWords.ReasonKey(a)));
    }

    [Fact]
    public void The_text_for_a_name_that_is_not_free_is_the_one_the_owner_decided()
    {
        Assert.Contains("\nsites.route.reason.name_unavailable = Dieser Name ist beim Proxy nicht frei, wähle einen anderen.\n", TextFile("de").ReplaceLineEndings("\n"));
    }

    private static Site SiteOf(string state, string route) => new(Guid.NewGuid(), "blog", state, false, false, route, null, 0, 0, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

    [Theory]
    [InlineData("draft", "none", false, "sites.draft", "accent")]
    [InlineData("draft", "active", true, "sites.draft", "accent")]
    [InlineData("published", "none", false, "sites.online", "ok")]
    [InlineData("published", "refused", false, "sites.online", "ok")]
    [InlineData("published", "active", true, "sites.online", "ok")]
    [InlineData("published", "asked", true, "sites.online_coming", "accent")]
    [InlineData("published", "cert_pending", true, "sites.online_coming", "accent")]
    [InlineData("published", "none", true, "sites.online_missing", "danger")]
    [InlineData("published", "refused", true, "sites.online_missing", "danger")]
    [InlineData("published", "removing", true, "sites.online_missing", "danger")]
    public void The_list_shows_one_badge_for_the_state_of_a_site(string state, string route, bool automatic, string key, string kind)
    {
        Assert.Equal((key, kind), RouteWords.ListState(SiteOf(state, route), automatic));
        var sets = Texts.Load(typeof(PagesHost).Assembly);
        Assert.All(Texts.Languages, l => Assert.True(sets[l].Has(key), $"no text '{key}' in '{l}'"));
    }

    [Theory]
    [InlineData("draft", "none", false, "example.com", "sites.draft_line")]
    [InlineData("draft", "none", false, null, "sites.draft_line")]
    [InlineData("published", "none", false, "blog.example.com", "sites.online_at")]
    [InlineData("published", "asked", true, "blog.example.com", "sites.online_at")]
    [InlineData("published", "refused", true, "blog.example.com", "sites.online_at")]
    [InlineData("published", "active", true, null, "sites.online_no_host")]
    [InlineData("published", "none", false, null, "sites.online_no_host")]
    public void The_state_line_and_the_badge_of_the_list_come_from_the_same_state(string state, string route, bool automatic, string? host, string line)
    {
        var site = SiteOf(state, route);
        Assert.Equal(line, RouteWords.StateLineKey(site, automatic, host));
        // a draft is a draft in both, a published site is never a draft in either
        Assert.Equal(state == "draft", RouteWords.ListState(site, automatic).Key == "sites.draft");
        var sets = Texts.Load(typeof(PagesHost).Assembly);
        Assert.All(Texts.Languages, l => Assert.True(sets[l].Has(line), $"no text '{line}' in '{l}'"));
    }

    private static string Render(IComponent part)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        var h = new Html(buffer, Texts.Load(typeof(PagesHost).Assembly)["en"]);
        part.Write(ref h);
        return System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static readonly RouteInfo Refused = new("refused", "blog.example.com", 8081, false, Automatic: true, Want: "present", Reason: "name_unavailable");

    [Fact]
    public void The_buttons_of_the_route_show_only_with_the_right_to_write()
    {
        var site = SiteOf("published", "refused");
        Assert.Contains("value=\"ask\"", Render(new RouteStatus(site, Refused, canWrite: true)));
        var reader = Render(new RouteStatus(site, Refused, canWrite: false));
        Assert.DoesNotContain("value=\"ask\"", reader);
        Assert.DoesNotContain("<form", reader);
        Assert.Contains("name is not free", reader);          // the reason itself stays
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void The_upload_hints_carry_no_noun_that_has_to_agree_with_the_number(string language)
    {
        var lines = TextFile(language).ReplaceLineEndings("\n").Split('\n');
        foreach (var key in new[] { "hint.uploaded = ", "hint.uploaded_replaced = " })
        {
            var text = lines.Single(l => l.StartsWith(key, StringComparison.Ordinal));
            Assert.DoesNotContain("Dateien", text);
            Assert.DoesNotContain("files", text);
        }
    }

    [Theory]
    [InlineData("text/html", 0, true)]
    [InlineData("text/css", 2 * 1024 * 1024, true)]
    [InlineData("text/css", 2 * 1024 * 1024 + 1, false)]
    [InlineData("image/png", 10, false)]
    [InlineData("application/octet-stream", 10, false)]
    public void The_editor_is_offered_for_a_text_type_up_to_two_megabytes(string type, long bytes, bool offered) => Assert.Equal(offered, ReadEditorText.Offers(type, bytes));
}
