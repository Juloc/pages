using System.Text.Json;
using System.Net;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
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
        Assert.True(JsonDocument.Parse(settings.Text).RootElement.GetProperty("caddyConnected").GetBoolean());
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
        // what changes a public address or opens a way in from outside asks every time, also when the person freed it
        async Task Asks(string tool, object arguments)
        {
            var r = await Tool(token, tool, arguments);
            Assert.True(r.IsError, tool);
            Assert.Contains("approval_needed", r.Text);
        }
        await Asks("rename_site", new { id = site, name = "journal" });
        Assert.Equal("blog", Ok(await Run(Svc<RenameSite>(), new RenameRequest(site, "journal"))).PreviousName);
        await Publish(site);
        await Pump();
        await Asks("ask_route_again", new { id = site });
        await Asks("create_preview_link", new { id = site });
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

    /// <summary>Runs the delete of a site as a tool call does (recorded, so it archives) and returns what the base keeps for the restore.</summary>
    private async Task<AiArchived> DeleteAsATool(Guid site, Guid? person = null)
    {
        var journal = new AiChangeJournal();
        await using var scope = _kit.App.Services.CreateAsyncScope();
        var rs = scope.ServiceProvider.GetRequiredService<RequestScope>();
        rs.SetClient(new ClientInfo("192.0.2.7", "test agent"));
        rs.UseCaller(new Caller(person ?? _admin, "admin", "tester", Caller.DefaultLanguage, Caller.DefaultTheme, null, await SessionOf(person ?? _admin), "", false, null));
        rs.NextWrite = new WriteHooks(Journal: journal);
        var result = await rs.Run(Svc<DeleteSite>(), site, CancellationToken.None);
        Assert.True(result.Ok, result.Error?.Code);
        return Assert.Single(journal.Archives);
    }

    [Fact]
    public async Task A_deleted_site_is_off_the_net_and_found_by_nothing_and_a_restore_brings_files_and_states_back()
    {
        await Settings("example.com", "preview.example.com");
        var site = await MakeSite("blog", "<h1>here</h1>");
        await Put(site, "img/a.bin", [1, 2, 3]);
        await Publish(site);
        var files = DiskHashes(site);
        var states = (await States(site)).Select(v => v.Id).ToList();
        Assert.Equal(HttpStatusCode.OK, (await Http("/", "blog.example.com", 8081)).StatusCode);

        var archived = await DeleteAsATool(site);
        Assert.Equal(HttpStatusCode.NotFound, (await Http("/", "blog.example.com", 8081)).StatusCode);
        Refused(await Run(Svc<ReadSite>(), site), "not_found");
        Refused(await Run(Svc<ReadSiteFiles>(), site), "not_found");
        Refused(await Run(Svc<ReadSiteVersions>(), site), "not_found");
        Refused(await Run(Svc<PublishSite>(), site), "not_found");
        Refused(await Run(Svc<UndoSiteChange>(), states[0]), "not_found");
        Assert.Empty(Ok(await Run(Svc<ReadSites>(), new SitesQuery(null, 30))).Page.Items);
        var (other, _) = await _kit.AddPersonAsync("other", "admin");
        Refused(await Run(Svc<RestoreSite>(), archived, person: other), "not_found");

        Ok(await Run(Svc<RestoreSite>(), archived));
        var back = Ok(await Run(Svc<ReadSite>(), site)).Site;
        Assert.Equal(("blog", "draft"), (back.Name, back.State));
        Assert.Equal(files, DiskHashes(site));
        Assert.Equal(files, await IndexHashes(site));
        Assert.Equal(states, (await States(site)).Select(v => v.Id).ToList());
        Refused(await Run(Svc<RestoreSite>(), archived), "not_found");       // it is not in the bin any more
    }

    [Fact]
    public async Task A_deleted_name_is_free_and_after_30_days_the_site_and_its_contents_are_gone()
    {
        var old = await MakeSite("blog", "<h1>old</h1>");
        await Put(old, "index.html", "<h1>changed</h1>");                     // a kept content
        var archived = await DeleteAsATool(old);
        var again = await MakeSite("blog", "<h1>new</h1>");
        Refused(await Run(Svc<RestoreSite>(), archived), "name_taken");

        var store = Svc<SiteStore>();
        Assert.Equal(0, await store.PurgeBinAsync(DateTimeOffset.UtcNow.AddDays(29)));
        Assert.Equal(1, await store.PurgeBinAsync(DateTimeOffset.UtcNow.AddDays(31)));
        var db = Svc<NpgsqlDataSource>();
        Assert.Equal(0, await db.ScalarAsync<long>("select count(*) from sites where id = $1", default, old));
        Assert.Equal(0, await db.ScalarAsync<long>("select count(*) from site_versions where site_id = $1", default, old));
        Assert.False(Directory.Exists(Svc<SiteFolders>().Of(old)));
        Assert.DoesNotContain(Directory.EnumerateFiles(Svc<SiteFolders>().Versions, "*", SearchOption.AllDirectories), f => File.ReadAllText(f) == "<h1>old</h1>");
        Ok(await Run(Svc<ReadSiteRow>(), again));
    }

    [Fact]
    public async Task Another_person_finds_no_site_with_any_tool_of_a_site()
    {
        await Settings("example.com", "preview.example.com");
        var site = await MakeSite("blog", "<h1>mine</h1>");
        await Publish(site);
        var states = (await States(site)).Count;
        var (other, _) = await _kit.AddPersonAsync("other", "admin");

        Refused(await Run(Svc<ReadSite>(), site, person: other), "not_found");
        Refused(await Run(Svc<ReadSiteText>(), new SitePath(site, "index.html"), person: other), "not_found");
        Refused(await Run(Svc<WriteSiteFile>(), new TextFileWrite(site, "index.html", "theirs"), person: other), "not_found");
        Refused(await Run(Svc<WriteSiteFiles>(), new ReplaceFiles(site, [new ReplaceFile("x.txt", "theirs")]), person: other), "not_found");
        Refused(await Run(Svc<MoveSiteFile>(), new MoveRequest(site, "index.html", "gone.html"), person: other), "not_found");
        Refused(await Run(Svc<DeleteSiteFile>(), new SitePath(site, "index.html"), person: other), "not_found");
        Refused(await Run(Svc<RenameSite>(), new RenameRequest(site, "theirs"), person: other), "not_found");
        Refused(await Run(Svc<SetSiteExternal>(), new ExternalSwitch(site, true), person: other), "not_found");
        Refused(await Run(Svc<PublishSite>(), site, person: other), "not_found");
        Refused(await Run(Svc<UnpublishSite>(), site, person: other), "not_found");
        Refused(await Run(Svc<AskRouteAgain>(), site, person: other), "not_found");
        Refused(await Run(Svc<CreatePreviewLink>(), site, person: other), "not_found");
        Refused(await Run(Svc<DeleteSite>(), site, person: other), "not_found");

        var mine = Ok(await Run(Svc<ReadSite>(), site)).Site;
        Assert.Equal(("blog", "published", false), (mine.Name, mine.State, mine.External));
        Assert.Equal(["index.html"], await PathsOf(site));
        Assert.Equal(states, (await States(site)).Count);
    }

    [Fact]
    public async Task The_dangerous_tools_say_so_and_always_ask_also_when_freed()
    {
        var site = await MakeSite("blog", "<h1>x</h1>");
        var calls = new Dictionary<string, object>
        {
            ["delete_site"] = new { id = site },
            ["delete_site_file"] = new { id = site, path = "index.html" },
            ["publish_site"] = new { id = site },
            ["set_site_external"] = new { id = site, external = true },
            ["update_pages_settings"] = new { domain = "example.org" },
        };
        foreach (var tool in calls.Keys) await Free(_admin, tool);
        var token = await TokenOf(_admin);

        var marked = (await ToolList(token)).Where(t => t.Value.GetProperty("annotations").TryGetProperty("destructiveHint", out var d) && d.GetBoolean()).Select(t => t.Key);
        Assert.Equal(calls.Keys.Order(StringComparer.Ordinal), marked.Order(StringComparer.Ordinal));
        foreach (var (tool, arguments) in calls)
        {
            var r = await Tool(token, tool, arguments);
            Assert.True(r.IsError, tool);
            Assert.Contains("approval_needed", r.Text);
        }
        Assert.Equal("draft", Ok(await Run(Svc<ReadSite>(), site)).Site.State);
        Assert.Equal(["index.html"], await PathsOf(site));
    }
}
