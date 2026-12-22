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

    [Fact]
    public async Task Writing_several_files_keeps_the_others_is_one_state_and_its_undo_is_byte_identical()
    {
        var site = await MakeSite("blog", "<h1>old</h1>");
        await Put(site, "keep.txt", "keep");
        await Put(site, "img/dot.bin", [0, 1, 250, 255]);
        var before = DiskHashes(site);
        var states = (await States(site)).Count;
        await Free(_admin, "write_site_files");
        var token = await TokenOf(_admin);

        var done = await Answered(token, "write_site_files", new { id = site, files = new object[] { new { path = "index.html", text = "<h1>new</h1>" }, new { path = "img/new.bin", base64 = "AQID" } } });
        Assert.Equal(2, done.GetProperty("written").GetInt32());
        Assert.Equal(["img/dot.bin", "img/new.bin", "index.html", "keep.txt"], await PathsOf(site));
        var after = await States(site);
        Assert.Equal(states + 1, after.Count);
        Assert.Equal("write_site_files", after[0].Via);
        var id = done.GetProperty("id").GetGuid();
        Assert.Equal(after[0].Id, id);

        Ok(await Run(Svc<UndoSiteChange>(), id));
        Assert.Equal(before, DiskHashes(site));
        Assert.Equal(before, await IndexHashes(site));
    }

    [Fact]
    public async Task Writing_one_file_and_moving_it_each_save_a_state_that_undoes_them()
    {
        var site = await MakeSite("blog", "<h1>old</h1>");
        var before = DiskHashes(site);
        await Free(_admin, "write_site_file");
        await Free(_admin, "move_site_file");
        var token = await TokenOf(_admin);

        var written = await Answered(token, "write_site_file", new { id = site, path = "css/a.css", text = "body{}" });
        var withFile = DiskHashes(site);
        var moved = await Answered(token, "move_site_file", new { id = site, from = "css/a.css", to = "css/b.css" });
        Assert.Equal(["css/b.css", "index.html"], await PathsOf(site));
        Ok(await Run(Svc<UndoSiteChange>(), moved.GetProperty("id").GetGuid()));
        Assert.Equal(withFile, DiskHashes(site));
        Ok(await Run(Svc<UndoSiteChange>(), written.GetProperty("id").GetGuid()));
        Assert.Equal(before, DiskHashes(site));

        var deleted = Ok(await Run(Svc<DeleteSiteFile>(), new SitePath(site, "index.html")));
        Ok(await Run(Svc<UndoSiteChange>(), deleted.Id!.Value));
        Assert.Equal(before, DiskHashes(site));
    }

    [Fact]
    public async Task A_write_that_does_not_fit_or_has_a_bad_path_writes_nothing()
    {
        var site = await MakeSite("blog", "<h1>old</h1>");
        var states = (await States(site)).Count;
        Refused(await Run(Svc<WriteSiteFiles>(), new ReplaceFiles(site, [new ReplaceFile("ok.txt", "x"), new ReplaceFile(".env", "x")])), "path_invalid");
        Refused(await Run(Svc<WriteSiteFiles>(), new ReplaceFiles(site, [])), "upload.none");
        var many = Enumerable.Range(0, SiteLimits.MaxFiles).Select(i => new ReplaceFile($"f{i}.txt", "x")).ToList();      // with index.html one too many
        Refused(await Run(Svc<WriteSiteFiles>(), new ReplaceFiles(site, many)), "too_many_files");
        Assert.Equal(["index.html"], await PathsOf(site));
        Assert.Equal(states, (await States(site)).Count);
    }

    [Fact]
    public async Task A_site_is_created_renamed_published_previewed_and_taken_back_and_no_answer_holds_the_key()
    {
        await SetUpProxy();
        await Settings("example.com", "preview.example.com");
        foreach (var tool in new[] { "create_site", "rename_site", "unpublish_site", "ask_route_again", "create_preview_link", "test_proxy" }) await Free(_admin, tool);
        var token = await TokenOf(_admin);
        var answers = new List<string>();
        async Task<JsonElement> Ask(string tool, object arguments)
        {
            var r = await Tool(token, tool, arguments);
            Assert.False(r.IsError, tool + ": " + r.Text);
            answers.Add(r.Text);
            return JsonDocument.Parse(r.Text).RootElement.Clone();
        }

        var site = (await Ask("create_site", new { name = "blog" })).GetProperty("id").GetGuid();
        var renamed = await Ask("rename_site", new { id = site, name = "journal" });
        Assert.Equal("blog", renamed.GetProperty("previousName").GetString());
        await Publish(site);
        await Pump();
        await Ask("ask_route_again", new { id = site });
        var link = await Ask("create_preview_link", new { id = site });
        Assert.StartsWith("https://preview.example.com/_preview/", link.GetProperty("url").GetString());
        await Ask("test_proxy", new { });
        Assert.Equal("draft", (await Ask("unpublish_site", new { id = site })).GetProperty("state").GetString());
        await Ask("read_site", new { id = site });
        await Ask("read_settings", new { });
        Assert.All(answers, a => { Assert.DoesNotContain(FakeProxy.Key, a); Assert.DoesNotContain("cdy_0123456789_", a); Assert.DoesNotContain("s3cret", a); });
    }

    [Fact]
    public async Task The_external_switch_and_the_settings_change_only_what_is_named()
    {
        var site = await MakeSite("blog", "<p>x</p>");
        Assert.True(Ok(await Run(Svc<SetSiteExternal>(), new ExternalSwitch(site, true))).External);
        Assert.False(Ok(await Run(Svc<SetSiteExternal>(), new ExternalSwitch(site, false))).External);

        await Settings("example.com", "preview.example.com", "server.example.com:8091");
        var changed = Ok(await Run(Svc<UpdatePagesSettings>(), new PagesSettings(null, "look.example.com")));
        Assert.Equal("preview.example.com", changed.Previous.PreviewHost);
        Assert.Equal(new PagesSettings("example.com", "look.example.com", "server.example.com:8091"), changed.Current);
        Assert.Equal(changed.Current, Ok(await Run(Svc<ReadPagesSettings>(), default)));
        Assert.Equal("", Ok(await Run(Svc<UpdatePagesSettings>(), new PagesSettings(null, null, ""))).Current.SitesTarget);
    }
}
