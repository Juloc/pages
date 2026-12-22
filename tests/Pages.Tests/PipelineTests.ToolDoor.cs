using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Base.Data;
using Base.Service;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Pages.Sites;

namespace Pages.Tests;

/// <summary>
/// The sites through the tool door of the base (<c>POST /api/mcp/v1</c>, an access token as the bearer): the tools of the sites, the key, the gate of a write (freed once by the person), and what <c>replace_site_files</c> checks before it writes.
/// </summary>
public sealed partial class PipelineTests
{
    private const string Replace = "replace_site_files";

    /// <summary>An access token of a person, made by the base's own service (a step-up pressed as on the page).</summary>
    /// <summary>The paths of a site's files, sorted.</summary>
    private async Task<List<string>> PathsOf(Guid site) => Ok(await Run(Svc<Pages.Sites.ReadSiteFiles>(), site)).Select(f => f.Path).Order(StringComparer.Ordinal).ToList();

    private async Task<string> TokenOf(Guid person, bool readOnly = false)
    {
        var made = Ok(await Run(Svc<CreateAccessToken>(), new NewAccessToken("script", 30, readOnly), person: person));
        return made.Token;
    }

    /// <summary>The person frees the tool (what the page /settings/ai-tools does after the press of "Really?").</summary>
    private async Task Free(Guid person, string tool)
    {
        await using var conn = await Svc<NpgsqlDataSource>().OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await FreedToolStore.SetAsync(SqlTx.Over(conn, tx), person, tool, FreedMode.Free, DateTimeOffset.UtcNow, CancellationToken.None);
        await tx.CommitAsync();
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> Door(string? token, object rpc)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/mcp/v1") { Content = new StringContent(JsonSerializer.Serialize(rpc), Encoding.UTF8, "application/json") };
        if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await _kit.Client.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        return (res.StatusCode, text.Length > 0 ? JsonDocument.Parse(text).RootElement.Clone() : default);
    }

    /// <summary>Calls a tool; returns whether it failed and the text of its answer.</summary>
    private async Task<(bool IsError, string Text)> Tool(string? token, string name, object arguments)
    {
        var (status, body) = await Door(token, new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name, arguments } });
        Assert.Equal(HttpStatusCode.OK, status);
        var result = body.GetProperty("result");
        return (result.GetProperty("isError").GetBoolean(), result.GetProperty("content")[0].GetProperty("text").GetString()!);
    }

    private static object[] One(string path, string text) => [new { path, text }];

    [Fact]
    public async Task The_door_refuses_no_token_a_wrong_token_and_a_revoked_token()
    {
        var call = new { jsonrpc = "2.0", id = 1, method = "tools/list" };
        Assert.Equal(HttpStatusCode.Unauthorized, (await Door(null, call)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Door("bat_" + new string('x', 43), call)).Status);
        var token = await TokenOf(_admin);
        Assert.Equal(HttpStatusCode.OK, (await Door(token, call)).Status);
        var id = Ok(await Run(Svc<ListAccessTokens>(), new None())).Tokens.Single().Id;
        Ok(await Run(Svc<RevokeAccessToken>(), id));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Door(token, call)).Status);
        // the session cookie is no key for the door
        var withCookie = new HttpRequestMessage(HttpMethod.Post, "/api/mcp/v1") { Content = new StringContent(JsonSerializer.Serialize(call), Encoding.UTF8, "application/json") };
        withCookie.Headers.Add("Cookie", SessionCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _kit.Client.SendAsync(withCookie)).StatusCode);
    }

    [Fact]
    public async Task A_list_shows_the_eight_main_tools_and_no_more()
    {
        var token = await TokenOf(_admin);
        var (_, body) = await Door(token, new { jsonrpc = "2.0", id = 1, method = "tools/list" });
        var names = body.GetProperty("result").GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()!).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["create_site", "publish_site", "read_site", "read_site_files", "read_sites", Replace, "undo_site_change", "write_site_file"], names);
    }

    [Fact]
    public async Task A_replace_asks_first_until_the_person_frees_it_and_writes_nothing_before()
    {
        var site = await MakeSite("blog", "<h1>old</h1>");
        var token = await TokenOf(_admin);
        var args = new { id = site, files = One("index.html", "<h1>new</h1>") };

        var asked = await Tool(token, Replace, args);
        Assert.True(asked.IsError);
        Assert.Contains("approval_needed", asked.Text);
        Assert.Equal(["index.html"], await PathsOf(site));
        Assert.Equal("<h1>old</h1>", await File.ReadAllTextAsync(Path.Combine(Svc<SiteFolders>().Of(site), "index.html")));

        await Free(_admin, Replace);
        var done = await Tool(token, Replace, args);
        Assert.False(done.IsError, done.Text);
        Assert.Equal("<h1>new</h1>", await File.ReadAllTextAsync(Path.Combine(Svc<SiteFolders>().Of(site), "index.html")));
    }

    [Fact]
    public async Task A_token_that_only_reads_never_replaces()
    {
        var site = await MakeSite("blog", "<h1>old</h1>");
        await Free(_admin, Replace);
        var token = await TokenOf(_admin, readOnly: true);
        var r = await Tool(token, Replace, new { id = site, files = One("index.html", "x") });
        Assert.True(r.IsError);
        Assert.Contains("read_only", r.Text);
    }

    [Fact]
    public async Task A_replace_publishes_nothing_new_keeps_the_state_drops_old_files_and_serves_the_new_ones()
    {
        var site = await MakeSite("blog", "<h1>old</h1>");
        Ok(await Run(Svc<SaveSiteFile>(), new SiteFileWrite(site, "old/page.html", new MemoryStream([1, 2]), 2)));
        Ok(await Run(Svc<SaveSiteFile>(), new SiteFileWrite(site, "gone.txt", new MemoryStream([1]), 1)));
        await Publish(site);
        await Free(_admin, Replace);
        var token = await TokenOf(_admin);

        var svg = "<svg xmlns=\"http://www.w3.org/2000/svg\"/>";
        var r = await Tool(token, Replace, new
        {
            id = site,
            files = new object[] { new { path = "index.html", text = "<h1>new</h1>" }, new { path = "img/dot.bin", base64 = Convert.ToBase64String([1, 2, 3]) }, new { path = "status.svg", text = svg } },
        });
        Assert.False(r.IsError, r.Text);
        using var answer = JsonDocument.Parse(r.Text);
        Assert.Equal(3, answer.RootElement.GetProperty("written").GetInt32());
        Assert.Equal(2, answer.RootElement.GetProperty("removed").GetInt32());
        Assert.Equal(12 + 3 + svg.Length, answer.RootElement.GetProperty("bytes").GetInt64());

        Assert.Equal(["img/dot.bin", "index.html", "status.svg"], await PathsOf(site));
        Assert.Equal("published", Ok(await Run(Svc<ReadSiteRow>(), site)).State);
        Assert.Equal("<h1>new</h1>", await Text(await Http("/", "blog.example.com", 8081)));
        Assert.Equal(svg, await Text(await Http("/status.svg", "blog.example.com", 8081)));
        Assert.Equal(HttpStatusCode.NotFound, (await Http("/gone.txt", "blog.example.com", 8081)).StatusCode);
    }

    [Theory]
    [InlineData(".env")]
    [InlineData("a/.git/x")]
    [InlineData("../x")]
    [InlineData("/abs.html")]
    [InlineData("a//b")]
    public async Task A_hidden_or_bad_path_refuses_the_whole_replace_and_writes_nothing(string bad)
    {
        var site = await MakeSite("blog", "<h1>old</h1>");
        await Free(_admin, Replace);
        var token = await TokenOf(_admin);
        var r = await Tool(token, Replace, new { id = site, files = new object[] { new { path = "index.html", text = "NEW" }, new { path = bad, text = "x" } } });
        Assert.True(r.IsError);
        Assert.Contains("path_invalid", r.Text);
        Assert.Contains(bad, r.Text);
        Assert.Equal(["index.html"], await PathsOf(site));
        Assert.Equal("<h1>old</h1>", await File.ReadAllTextAsync(Path.Combine(Svc<SiteFolders>().Of(site), "index.html")));
    }

    [Fact]
    public async Task A_replace_checks_the_shape_of_the_set_before_it_writes()
    {
        var site = await MakeSite("blog", "<h1>old</h1>");
        await Free(_admin, Replace);
        var token = await TokenOf(_admin);
        async Task Expect(string code, params object[] files)
        {
            var r = await Tool(token, Replace, new { id = site, files });
            Assert.True(r.IsError, code);
            Assert.Contains(code, r.Text);
            Assert.Equal("<h1>old</h1>", await File.ReadAllTextAsync(Path.Combine(Svc<SiteFolders>().Of(site), "index.html")));
        }
        await Expect("upload.none");
        await Expect("path_twice", new { path = "a.html", text = "1" }, new { path = "a.html", text = "2" });
        await Expect("file_content", new { path = "a.html" });
        await Expect("file_content", new { path = "a.html", text = "1", base64 = "AQ==" });
        await Expect("base64_invalid", new { path = "a.bin", base64 = "***not base64***" });
        Assert.Equal(["index.html"], await PathsOf(site));
    }

    [Fact]
    public async Task Limits_refuse_a_replace_before_anything_is_written()
    {
        var site = await MakeSite("blog", "<h1>old</h1>");
        await Free(_admin, Replace);
        async Task Expect(string code, IReadOnlyList<ReplaceFile> files)
        {
            var r = await Run(Svc<ReplaceSiteFiles>(), new ReplaceFiles(site, files));
            Refused(r, code);
            Assert.Equal(["index.html"], await PathsOf(site));
        }
        // a file over 50 MB
        var big = new string('a', (int)SiteLimits.MaxFile + 1);
        await Expect("file_too_large", [new ReplaceFile("big.txt", big)]);
        // a set over 200 MB (every file within its own limit; the same text is used five times)
        var fifty = new string('a', (int)SiteLimits.MaxFile);
        await Expect("site_too_large", [.. Enumerable.Range(0, 5).Select(i => new ReplaceFile($"f{i}.txt", fifty))]);
        // more files than a site holds
        await Expect("too_many_files", [.. Enumerable.Range(0, SiteLimits.MaxFiles + 1).Select(i => new ReplaceFile($"f{i}.txt", "x"))]);
        // a request over the body limit of the door (4 MiB) never reaches the service
        await Free(_admin, Replace);
        var token = await TokenOf(_admin);
        var (status, _) = await Door(token, new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = Replace, arguments = new { id = site, files = One("index.html", new string('b', 5 * 1024 * 1024)) } } });
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, status);
        Assert.Equal("<h1>old</h1>", await File.ReadAllTextAsync(Path.Combine(Svc<SiteFolders>().Of(site), "index.html")));
        // and a replace just under it works
        var ok = await Tool(token, Replace, new { id = site, files = One("index.html", new string('c', 3 * 1024 * 1024)) });
        Assert.False(ok.IsError, ok.Text);
    }

    [Fact]
    public async Task The_site_of_another_person_is_not_found_and_the_tools_list_only_the_own_sites()
    {
        var mine = await MakeSite("mine", "<h1>mine</h1>");
        var (other, _) = await _kit.AddPersonAsync("other", "admin");
        var theirs = Ok(await Run(Svc<CreateSite>(), new SiteRequest("theirs"), person: other)).Id;
        Ok(await Run(Svc<SaveSiteFile>(), new SiteFileWrite(theirs, "secret.html", new MemoryStream([1, 2, 3]), 3), person: other));
        await Free(_admin, Replace);
        var token = await TokenOf(_admin);

        var r = await Tool(token, Replace, new { id = theirs, files = One("index.html", "mine now") });
        var missing = await Tool(token, Replace, new { id = Guid.NewGuid(), files = One("index.html", "x") });
        Assert.True(r.IsError);
        Assert.Contains("not_found", r.Text);
        Assert.Equal(missing, r);                                        // the same answer as a site that does not exist
        Assert.Equal(["index.html", "secret.html"], Ok(await Run(Svc<ReadSiteFiles>(), theirs, person: other)).Select(f => f.Path));
        Assert.DoesNotContain("mine now", await File.ReadAllTextAsync(Path.Combine(Svc<SiteFolders>().Of(theirs), "index.html")));

        var sites = await Tool(token, "read_sites", new { });
        Assert.False(sites.IsError, sites.Text);
        Assert.Contains("mine", sites.Text);
        Assert.DoesNotContain("theirs", sites.Text);
        var listed = await Tool(token, "read_site_files", new { id = mine });
        Assert.False(listed.IsError, listed.Text);
        Assert.Contains("index.html", listed.Text);
        var foreign = await Tool(token, "read_site_files", new { id = theirs });
        Assert.True(foreign.IsError);
        Assert.DoesNotContain("secret.html", foreign.Text);
    }
}
