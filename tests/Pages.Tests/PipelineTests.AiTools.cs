using System.Text.Json;
using Base.Service;
using Pages.Settings;
using Pages.Sites;

namespace Pages.Tests;

/// <summary>
/// What a person can do with their sites, as tools of the base's door (docs/ARCHITECTURE.md, "Tools for an AI"): the reads, the writes of files, the sites and the bin. A dangerous tool is never freed, so its service is called
/// directly as the person; the routine ones also go through the door.
/// </summary>
public sealed partial class PipelineTests
{
    private async Task<Dictionary<string, JsonElement>> ToolList(string token)
    {
        var (_, body) = await Door(token, new { jsonrpc = "2.0", id = 1, method = "tools/list", @params = new { all = true } });
        return body.GetProperty("result").GetProperty("tools").EnumerateArray().ToDictionary(t => t.GetProperty("name").GetString()!);
    }

    private async Task<JsonElement> Answered(string token, string tool, object arguments)
    {
        var r = await Tool(token, tool, arguments);
        Assert.False(r.IsError, r.Text);
        return JsonDocument.Parse(r.Text).RootElement.Clone();
    }

    [Fact]
    public async Task The_reads_show_a_site_its_address_a_text_file_and_the_settings_without_the_key()
    {
        await SetUpProxy();
        var site = await MakeSite("blog", "<h1>hello</h1>");
        var token = await TokenOf(_admin);

        var one = await Answered(token, "read_site", new { id = site });
        Assert.Equal("blog", one.GetProperty("site").GetProperty("name").GetString());
        Assert.Equal("blog.example.com", one.GetProperty("route").GetProperty("host").GetString());

        var text = await Answered(token, "read_site_text", new { id = site, path = "index.html" });
        Assert.Equal("<h1>hello</h1>", text.GetProperty("text").GetString());

        var settings = await Tool(token, "read_settings", new { });
        Assert.False(settings.IsError, settings.Text);
        Assert.Contains("\"caddyConnected\":true", settings.Text);
        Assert.Contains("example.com", settings.Text);
        Assert.DoesNotContain(FakeProxy.Key, settings.Text);
        Assert.DoesNotContain("cdy_", settings.Text);
        Assert.DoesNotContain(FakeProxy.Address, settings.Text);

        var tools = await ToolList(token);
        foreach (var name in new[] { "read_site", "read_site_text", "read_settings" }) Assert.True(tools[name].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean(), name);
    }

    [Fact]
    public async Task Only_a_text_file_of_at_most_200_kilobytes_is_read()
    {
        var site = await MakeSite("blog", "<h1>x</h1>");
        await Put(site, "pic.png", [1, 2, 3]);
        await Put(site, "big.txt", new string('a', (int)ReadSiteText.MaxBytes + 1));
        await Put(site, "fits.txt", new string('a', (int)ReadSiteText.MaxBytes));
        Refused(await Run(Svc<ReadSiteText>(), new SitePath(site, "pic.png")), "not_readable_text");
        Refused(await Run(Svc<ReadSiteText>(), new SitePath(site, "big.txt")), "not_readable_text");
        Ok(await Run(Svc<ReadSiteText>(), new SitePath(site, "fits.txt")));
        Refused(await Run(Svc<ReadSiteText>(), new SitePath(site, "../x")), "path_invalid");
    }
}
