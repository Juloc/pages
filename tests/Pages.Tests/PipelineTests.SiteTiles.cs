using Base.Service;
using Pages.Sites;

namespace Pages.Tests;

/// <summary>The tiles of the start page: state, address, space, the last change, and only the own sites.</summary>
public sealed partial class PipelineTests
{
    /// <summary>The tile of one site, cut out of the start page.</summary>
    private static string Tile(string html, Guid id) => html.Split("<section").Single(p => p.Contains($"href=\"/sites/{id:D}\"")).Split("</section>")[0];

    [Fact]
    public async Task A_draft_shows_its_later_address_without_a_link_and_an_online_site_links_to_the_website()
    {
        var draft = await MakeSite("draft-one", "<p>x</p>");
        var online = await MakeSite("online-one", "<p>y</p>");
        await Publish(online);
        var html = await Text(await Page("/"));

        var d = Tile(html, draft);
        Assert.Contains("draft-one.example.com", d);
        Assert.DoesNotContain("https://draft-one.example.com", d);
        Assert.DoesNotContain("target=\"_blank\"", d);
        Assert.Contains("Draft", d);

        var o = Tile(html, online);
        Assert.Contains("href=\"https://online-one.example.com/\"", o);
        Assert.Contains("target=\"_blank\"", o);
        Assert.Contains("Online", o);
        Assert.Contains("1 file", o);
        Assert.Contains("role=\"meter\"", o);
        Assert.Contains("changed", o);
        Assert.Contains("On the page", o);                       // made through the page's service
    }

    [Fact]
    public async Task A_published_site_without_its_route_says_so_on_its_tile()
    {
        var id = await MakeSite("lost", "<p>x</p>");
        await Publish(id);
        Ok(await Run(Svc<Pages.Settings.ChangeProxyKey>(), new Pages.Settings.ProxyKeyRequest(FakeProxy.Key)));
        Ok(await Run(Svc<Pages.Settings.UpdateProxySettings>(), new Pages.Settings.ProxySettingsRequest(FakeProxy.Address, true)));
        var tile = Tile(await Text(await Page("/")), id);
        Assert.Contains("Online, route missing", tile);
        Assert.Contains("href=\"https://lost.example.com/\"", tile);
    }

    [Fact]
    public async Task The_start_page_of_another_person_holds_no_site_of_the_first()
    {
        var id = await MakeSite("mine-only", "<p>x</p>");
        await Publish(id);
        var (_, other) = await _kit.AddPersonAsync("other", "admin");
        var html = await Text(await AsOther(other, HttpMethod.Get, "/"));
        Assert.DoesNotContain("mine-only", html);
        Assert.DoesNotContain(id.ToString("D"), html);
    }

    [Fact]
    public async Task The_last_change_names_a_script_that_came_with_a_token_and_an_ai_of_the_hub()
    {
        var site = await MakeSite("who", "<p>x</p>");
        var token = await TokenOf(_admin);
        await Free(_admin, Replace);
        var (error, text) = await Tool(token, Replace, new { id = site, files = One("index.html", "<p>script</p>") });
        Assert.False(error, text);
        Assert.Equal("script", Ok(await Run(Svc<ReadSites>(), new SitesQuery())).Page.Items.Single().ChangedBy);
        Assert.Contains("Script", Tile(await Text(await Page("/")), site));

        // an AI comes with the hub's statement, which this test cannot sign: the store is told who it is, and the mapping of the caller is asked by itself
        await Svc<SiteFileStore>().WriteAsync(_admin, site, "ai.txt", new MemoryStream([1]), 1, via: "write_site_file", by: SiteActor.Ai);
        Assert.Contains("AI", Tile(await Text(await Page("/")), site));
        var caller = new Caller(_admin, "admin", "tester", "en", "auto", null, Guid.NewGuid(), "", false);
        Assert.Equal(SiteActor.Page, SiteActor.Of(caller));
        Assert.Equal(SiteActor.Ai, SiteActor.Of(caller with { Via = Via.Hub }));
        Assert.Equal(SiteActor.Ai, SiteActor.Of(caller with { Via = Via.Rule }));
        Assert.Equal(SiteActor.Script, SiteActor.Of(caller with { Via = Via.Token }));
    }

    [Fact]
    public async Task A_site_without_a_state_shows_only_the_time()
    {
        var site = Ok(await Run(Svc<CreateSite>(), new SiteRequest("new-one"))).Id;
        var row = Ok(await Run(Svc<ReadSites>(), new SitesQuery())).Page.Items.Single();
        Assert.Null(row.ChangedAt);
        Assert.Null(row.ChangedBy);
        var tile = Tile(await Text(await Page("/")), site);
        Assert.Contains("changed", tile);
        Assert.DoesNotContain(" · On the page", tile);
    }
}
