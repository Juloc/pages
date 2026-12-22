using System.Net;
using Base.Service;
using Base.Ui;
using Base.Web;
using Pages.Sites;

namespace Pages.Tests;

/// <summary>The tabs of a site, its states and the deleted sites as pages: without script, only for their person, and "bring back", "undo" and "restore" as ordinary posts.</summary>
public sealed partial class PipelineTests
{
    private async Task<HttpResponseMessage> AsOther(string token, HttpMethod method, string url, params (string, string)[] fields)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Add("Cookie", Cookies.SessionName(new AppId(PagesHost.AppIdValue), https: false) + "=" + token);
        if (method == HttpMethod.Post)
        {
            req.Content = new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2)));
            req.Headers.Add("Origin", "http://localhost");
            req.Headers.Add("X-Base", "1");
            req.Headers.Add("Sec-Fetch-Site", "same-origin");
        }
        return await _kit.Client.SendAsync(req);
    }

    [Fact]
    public async Task Each_tab_is_a_page_of_its_own_that_answers_without_script_and_marks_itself()
    {
        var id = await MakeSite("tabs", "<p>x</p>");
        await Publish(id);
        foreach (var (url, part) in new[] { ($"/sites/{id:D}", "index.html"), ($"/sites/{id:D}/states", "Online now"), ($"/sites/{id:D}/address", "value=\"unpublish\"") })
        {
            var response = await Page(url);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await Text(response);
            Assert.Contains(part, html);
            Assert.Contains($"href=\"/sites/{id:D}/states\"", html);
            Assert.Contains($"href=\"/sites/{id:D}/address\"", html);
            Assert.Contains($"href=\"{url}\" aria-current=\"page\"", html);
        }
    }

    [Fact]
    public async Task A_site_without_a_state_says_so()
    {
        var made = Ok(await Run(Svc<CreateSite>(), new SiteRequest("nostate")));
        Assert.Contains("No state yet", await Text(await Page($"/sites/{made.Id:D}/states")));
    }

    [Fact]
    public async Task Another_person_finds_no_tab_no_state_and_no_deleted_site()
    {
        var id = await MakeSite("mine", "<p>x</p>");
        await Put(id, "a.txt", "a");
        var state = (await States(id))[0].Id;
        var (_, other) = await _kit.AddPersonAsync("other", "admin");
        foreach (var url in new[] { $"/sites/{id:D}", $"/sites/{id:D}/states", $"/sites/{id:D}/address", $"/sites/{id:D}/states/{state:D}" })
            Assert.Equal(HttpStatusCode.NotFound, (await AsOther(other, HttpMethod.Get, url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AsOther(other, HttpMethod.Post, $"/sites/{id:D}/states", ("state", state.ToString("D")))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AsOther(other, HttpMethod.Post, $"/sites/{id:D}/states/{state:D}/undo")).StatusCode);
        // a state of another site of the own person is not found under this site's address either
        var second = await MakeSite("second", "<p>y</p>");
        Assert.Equal(HttpStatusCode.NotFound, (await Page($"/sites/{second:D}/states/{state:D}")).StatusCode);

        Ok(await Run(Svc<DeleteSite>(), id));
        Assert.DoesNotContain("mine", await Text(await AsOther(other, HttpMethod.Get, "/deleted")));
        Assert.DoesNotContain("href=\"/deleted\"", await Text(await AsOther(other, HttpMethod.Get, "/")));
        Assert.Equal(HttpStatusCode.NotFound, (await AsOther(other, HttpMethod.Post, $"/deleted/{id:D}/restore")).StatusCode);
        Assert.Contains("mine", await Text(await Page("/deleted")));
    }

    [Fact]
    public async Task Bringing_back_from_the_page_is_byte_for_byte_saves_a_new_state_and_the_undo_of_the_toast_works_once()
    {
        var id = await MakeSite("back", "<h1>one</h1>");
        await Put(id, "img/dot.bin", [0, 1, 2, 250, 255]);
        var wanted = DiskHashes(id);
        var target = (await States(id))[0];
        await ReplaceWith(id, ("index.html", "<h1>two</h1>"));
        var replaced = DiskHashes(id);
        var count = (await States(id)).Count;

        var list = await Text(await Page($"/sites/{id:D}/states"));
        Assert.Contains("name=\"state\" value=\"" + target.Id.ToString("D"), list);
        var detail = await Text(await Page($"/sites/{id:D}/states/{(await States(id))[0].Id:D}"));
        Assert.Contains("img/dot.bin", detail);                              // removed by the replace
        Assert.Contains("index.html", detail);

        var back = await PostForm($"/sites/{id:D}/states", ("state", target.Id.ToString("D")));
        Assert.Equal(HttpStatusCode.SeeOther, back.StatusCode);
        Assert.Equal(wanted, DiskHashes(id));
        var states = await States(id);
        Assert.Equal(count + 1, states.Count);
        var undo = $"/sites/{id:D}/states/{states[0].Id:D}/undo";
        Assert.Contains(undo, Uri.UnescapeDataString(string.Join(";", back.Headers.GetValues("Set-Cookie"))));

        var undone = await PostForm(undo);
        Assert.Equal(HttpStatusCode.SeeOther, undone.StatusCode);
        Assert.Equal(replaced, DiskHashes(id));
        var again = await PostForm(undo);
        Assert.Equal(HttpStatusCode.SeeOther, again.StatusCode);
        Assert.Contains("hint.state_undo_late", Uri.UnescapeDataString(string.Join(";", again.Headers.GetValues("Set-Cookie"))));
        Assert.Equal(replaced, DiskHashes(id));                              // it never flips back
    }

    [Fact]
    public async Task A_deleted_site_is_linked_under_the_list_and_restores_as_a_draft_and_a_taken_name_says_so()
    {
        var id = await MakeSite("binned", "<p>x</p>");
        await Publish(id);
        Assert.DoesNotContain("href=\"/deleted\"", await Text(await Page("/")));

        var deleted = await PostForm($"/sites/{id:D}/delete");
        Assert.Contains($"/deleted/{id:D}/restore", Uri.UnescapeDataString(string.Join(";", deleted.Headers.GetValues("Set-Cookie"))));
        Assert.Contains("href=\"/deleted\"", await Text(await Page("/")));
        var bin = await Text(await Page("/deleted"));
        Assert.Contains("binned", bin);
        Assert.Contains("30 days left", bin);

        // the name is in use meanwhile: the page says so and nothing is restored
        var taken = await MakeSite("binned", "<p>y</p>");
        var refused = await PostForm($"/deleted/{id:D}/restore");
        Assert.Equal("/deleted?taken=1", refused.Headers.Location!.OriginalString);
        Assert.Contains("name is in use", await Text(await Page("/deleted?taken=1")));
        Ok(await Run(Svc<DeleteSite>(), taken));

        var restored = await PostForm($"/deleted/{id:D}/restore");
        Assert.Equal($"/sites/{id:D}", restored.Headers.Location!.OriginalString);
        Assert.Equal("draft", Ok(await Run(Svc<ReadSiteRow>(), id)).State);
    }
}
