using System.Net;
using System.Text;
using Base.Service;
using Base.Ui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Base.Web;
using Pages.Proxy;
using Pages.Settings;
using Pages.Sites;

namespace Pages.Tests;

/// <summary>The pages of the app asked through the whole pipeline as a signed-in administrator (a session cookie and the header of a script in place of the form token, as a test of a post may): they work without script, the upload checks every path, the download is never a page, the delete asks for a proof, and the route job tells the live region.</summary>
public sealed partial class PipelineTests
{
    private string SessionCookie => Cookies.SessionName(new AppId(PagesHost.AppIdValue), https: false) + "=" + _token;

    private async Task<HttpResponseMessage> Page(string url, string? partHeader = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("Cookie", SessionCookie);
        req.Headers.Add("Accept-Language", "en");
        if (partHeader is not null) req.Headers.Add("X-Base-Part", partHeader);
        return await _kit.Client.SendAsync(req);
    }

    private async Task<HttpResponseMessage> Post(string url, HttpContent content)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
        req.Headers.Add("Cookie", SessionCookie);
        req.Headers.Add("Origin", "http://localhost");
        req.Headers.Add("X-Base", "1");                       // the header of a script takes the place of the form token (SEC-04)
        req.Headers.Add("Sec-Fetch-Site", "same-origin");
        return await _kit.Client.SendAsync(req);
    }

    private Task<HttpResponseMessage> PostForm(string url, params (string, string)[] fields) =>
        Post(url, new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2))));

    private async Task<HttpResponseMessage> Upload(Guid site, params (string Field, string Name, byte[] Bytes)[] files)
    {
        var form = new MultipartFormDataContent();
        foreach (var (field, name, bytes) in files) form.Add(new ByteArrayContent(bytes), field, name);
        return await Post($"/sites/{site:D}/upload", form);
    }

    private async Task<List<string>> PathsOf(Guid site) => Ok(await Run(Svc<ReadSiteFiles>(), site)).Select(f => f.Path).ToList();

    [Fact]
    public async Task The_list_the_site_and_the_settings_are_pages_that_work_without_script()
    {
        var made = await PostForm("/sites/new", ("name", "blog"));
        Assert.Equal(HttpStatusCode.SeeOther, made.StatusCode);
        var site = Ok(await Run(Svc<ReadSites>(), new SitesQuery(null, 30))).Page.Items.Single();
        Assert.Equal("/sites/" + site.Id.ToString("D"), made.Headers.Location!.OriginalString);

        var list = await Text(await Page("/"));
        Assert.Contains("blog", list);
        Assert.Contains($"/sites/{site.Id:D}", list);
        Assert.Contains("/sites/new", list);                         // the action of the page ("New site"), also the pill's "+" on a phone

        var one = await Text(await Page($"/sites/{site.Id:D}"));
        Assert.Contains($"action=\"/sites/{site.Id:D}\"", one);                            // the buttons are forms
        Assert.Contains("value=\"publish\"", one);
        Assert.Contains($"action=\"/sites/{site.Id:D}/upload\"", one);                      // the upload is a real form with real file inputs
        Assert.Contains("enctype=\"multipart/form-data\"", one);
        Assert.Contains("webkitdirectory", one);                                            // the folder choice
        Assert.Contains("data-region=\"route\"", one);                                      // the live region, with its state of the load inside
        Assert.Contains(RouteLive.Stream, one);
        Assert.Contains("index.html", one);

        var settings = await Text(await Page("/settings"));
        Assert.Contains("name=\"domain\"", settings);
        Assert.Contains("name=\"previewHost\"", settings);
        Assert.Contains("name=\"url\"", settings);
        Assert.DoesNotContain(FakeProxy.Key, settings);

        // a name that is taken or refused is said at the form, and nothing is made
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PostForm("/sites/new", ("name", "blog"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PostForm("/sites/new", ("name", "admin"))).StatusCode);
        Assert.Single(Ok(await Run(Svc<ReadSites>(), new SitesQuery(null, 30))).Page.Items);

        // publish and take back through the form of the page
        Assert.Equal(HttpStatusCode.SeeOther, (await PostForm($"/sites/{site.Id:D}", ("do", "publish"))).StatusCode);
        Assert.Equal("published", Ok(await Run(Svc<ReadSiteRow>(), site.Id)).State);
        Assert.Equal(HttpStatusCode.SeeOther, (await PostForm($"/sites/{site.Id:D}", ("do", "unpublish"))).StatusCode);
        Assert.Equal("draft", Ok(await Run(Svc<ReadSiteRow>(), site.Id)).State);
        // the switches
        Assert.Equal(HttpStatusCode.SeeOther, (await PostForm($"/sites/{site.Id:D}", ("do", "settings"), ("external", "1"))).StatusCode);
        var changed = Ok(await Run(Svc<ReadSiteRow>(), site.Id));
        Assert.True(changed.External);
        Assert.False(changed.FallbackIndex);
    }

    [Fact]
    public async Task A_file_row_links_to_the_editor_and_holds_no_page_of_the_file()
    {
        var id = await MakeSite("rows", "<p>x</p>");
        var html = await Text(await Page($"/sites/{id:D}"));
        Assert.Contains($"/sites/{id:D}/edit?path=index.html", html);
        Assert.DoesNotContain("/file?path=", html);
    }

    [Fact]
    public async Task The_row_menu_holds_only_the_actions_the_tap_does_not_do()
    {
        var id = await MakeSite("menu", "<p>x</p>");
        Ok(await Run(Svc<WriteSiteFile>(), new SiteFileWrite(id, "logo.png", new MemoryStream([1, 2, 3]), 3)));
        var html = await Text(await Page($"/sites/{id:D}"));
        static int Count(string text, string part) => text.Split(part).Length - 1;
        // a text file: the tap is the editor (once, no second edit link), the menu offers the download
        Assert.Equal(1, Count(html, $"/edit?path=index.html"));
        Assert.Equal(1, Count(html, $"/download?path=index.html"));
        // a picture: the tap is the download (once), no editor, the menu has no second download link
        Assert.Equal(0, Count(html, $"/edit?path=logo.png"));
        Assert.Equal(1, Count(html, $"/download?path=logo.png"));
        Assert.Equal(1, Count(html, $"/move?path=logo.png"));
        Assert.Equal(1, Count(html, $"/delete-file?path=logo.png"));
    }

    [Fact]
    public async Task The_page_of_the_file_table_is_kept_through_the_row_links_and_every_file_action_and_a_gone_path_still_shows_the_right_page()
    {
        var id = await MakeSite("pager", "<p>x</p>");
        for (var i = 0; i < 90; i++) Ok(await Run(Svc<WriteSiteFile>(), new SiteFileWrite(id, $"f{i:D3}.txt", new MemoryStream([1]), 1)));
        // the third page starts after the last row of the second (40 rows a page)
        var html = await Text(await Page($"/sites/{id:D}?after=f079.txt"));
        Assert.Contains("f080.txt", html);
        Assert.DoesNotContain(">f079.txt<", html);                 // no row for it (the links carry it as after=)
        Assert.Contains($"/sites/{id:D}/edit?path=f080.txt&amp;after=f079.txt", html);
        Assert.Contains($"/sites/{id:D}/delete-file?path=f080.txt&amp;after=f079.txt", html);
        Assert.Contains($"/sites/{id:D}/move?path=f080.txt&amp;after=f079.txt", html);
        // the first page carries no after in its row links
        var first = await Text(await Page($"/sites/{id:D}"));
        Assert.Contains($"/sites/{id:D}/edit?path=f000.txt\"", first);
        // an after that no file has (it was moved or deleted) starts at the next path in order; a value that is no path is the first page
        var gone = await Text(await Page($"/sites/{id:D}?after=f0795.txt"));
        Assert.Contains("f080.txt", gone);
        Assert.DoesNotContain(">f079.txt<", gone);
        Assert.Contains("f000.txt", await Text(await Page($"/sites/{id:D}?after=../x")));
        // the dialogs and the editor go back to that page, and a post answers with it
        var del = await Text(await Page($"/sites/{id:D}/delete-file?path=f080.txt&after=f079.txt"));
        Assert.Contains($"/sites/{id:D}?after=f079.txt", del.Replace("&amp;", "&"));
        var edit = await Text(await Page($"/sites/{id:D}/edit?path=f080.txt&after=f079.txt"));
        Assert.Contains($"/sites/{id:D}?after=f079.txt", edit.Replace("&amp;", "&"));
        var deleted = await PostForm($"/sites/{id:D}/delete-file?path=f080.txt&after=f079.txt");
        Assert.Equal(HttpStatusCode.SeeOther, deleted.StatusCode);
        Assert.EndsWith("?after=f079.txt", deleted.Headers.Location!.OriginalString);
        var moved = await PostForm($"/sites/{id:D}/move?path=f081.txt&after=f079.txt", ("to", "g081.txt"));
        Assert.EndsWith("?after=f079.txt", moved.Headers.Location!.OriginalString);
        var saved = await PostForm($"/sites/{id:D}/edit?path=f082.txt&after=f079.txt", ("text", "a"));
        Assert.EndsWith("?after=f079.txt", saved.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task The_upload_checks_every_path_twice_drops_the_folder_name_and_keeps_the_limits()
    {
        var id = await MakeSite("up", "<p>x</p>");
        var small = new byte[] { 1, 2, 3 };
        // a way out is refused before anything is written, in a file name as in a folder
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Upload(id, ("files", "site/../x", small))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Upload(id, ("files", "/etc/x", small))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Upload(id, ("files", "..\\x", small))).StatusCode);
        Assert.Equal(new[] { "index.html" }, (await PathsOf(id)).ToArray());
        // a folder alone (its own name is not part of the path) with a dot-file (left out); then a file and a folder together (the folder keeps its name)
        var ok = await Upload(id, ("files", "mysite/css/a.css", small), ("files", "mysite/.git/config", small));
        Assert.Equal(HttpStatusCode.SeeOther, ok.StatusCode);
        Assert.Equal(new[] { "css/a.css", "index.html" }, (await PathsOf(id)).Order().ToArray());
        Assert.Equal(HttpStatusCode.SeeOther, (await Upload(id, ("files", "a.txt", small), ("files", "more/b.css", small))).StatusCode);
        Assert.Equal(new[] { "a.txt", "css/a.css", "index.html", "more/b.css" }, (await PathsOf(id)).Order().ToArray());
        // nothing chosen is said, not a silent success
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post($"/sites/{id:D}/upload", new MultipartFormDataContent { { new StringContent("x"), "other" } })).StatusCode);
        // a file of 51 MB is refused by the limit of a file, 49 MB is taken
        var big = await Upload(id, ("files", "big.bin", new byte[51 * 1024 * 1024]));
        Assert.NotEqual(HttpStatusCode.SeeOther, big.StatusCode);
        Assert.DoesNotContain("big.bin", await PathsOf(id));
        Assert.Equal(HttpStatusCode.SeeOther, (await Upload(id, ("files", "fine.bin", new byte[49_000_000]))).StatusCode);
        Assert.Contains("fine.bin", await PathsOf(id));
        // a body larger than the page takes (100 MB) is refused before it is read
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Upload(id, ("files", "huge.bin", new byte[101 * 1024 * 1024]))).StatusCode);
        // the upload is a post only and needs the permission of a writer
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Page($"/sites/{id:D}/upload")).StatusCode);
    }

    [Fact]
    public async Task One_upload_box_takes_a_folder_in_the_field_files_and_lands_it_with_its_folders()
    {
        var id = await MakeSite("up1", "<p>x</p>");
        var small = new byte[] { 1, 2, 3 };
        var ok = await Upload(id, ("files", "pics/img/a.png", small), ("files", "pics/b.png", small), ("files", "c.txt", small));
        Assert.Equal(HttpStatusCode.SeeOther, ok.StatusCode);
        Assert.Equal(new[] { "c.txt", "index.html", "pics/b.png", "pics/img/a.png" }, (await PathsOf(id)).Order().ToArray());   // a folder and a file: names kept
        var one = await MakeSite("up2", "<p>x</p>");
        Assert.Equal(HttpStatusCode.SeeOther, (await Upload(one, ("files", "site/index.html", small), ("files", "site/css/a.css", small))).StatusCode);
        Assert.Equal(new[] { "css/a.css", "index.html" }, (await PathsOf(one)).Order().ToArray());                                 // one folder: it is the site
        var two = await MakeSite("up3", "<p>x</p>");
        Assert.Equal(HttpStatusCode.SeeOther, (await Upload(two, ("files", "css/a.css", small), ("files", "js/a.css", small))).StatusCode);
        Assert.Equal(new[] { "css/a.css", "index.html", "js/a.css" }, (await PathsOf(two)).Order().ToArray());                     // two folders: never merged
    }

    [Fact]
    public async Task The_dialogs_of_a_file_refuse_a_missing_or_unknown_path_and_an_unknown_site()
    {
        var id = await MakeSite("dialogs", "<p>x</p>");
        Ok(await Run(Svc<WriteSiteFile>(), new SiteFileWrite(id, "css/site.css", new MemoryStream([1]), 1)));
        foreach (var dialog in new[] { "delete-file", "move" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await Page($"/sites/{id:D}/{dialog}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Page($"/sites/{id:D}/{dialog}?path=nothing.html")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Page($"/sites/{id:D}/{dialog}?path=cs")).StatusCode);          // a start of a folder name is no folder
            Assert.Equal(HttpStatusCode.NotFound, (await Page($"/sites/{Guid.NewGuid():D}/{dialog}?path=index.html")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Page($"/sites/{id:D}/{dialog}?path=index.html")).StatusCode);
        }
        // a folder is asked as a folder, a file as a file
        Assert.Equal(HttpStatusCode.OK, (await Page($"/sites/{id:D}/delete-file?path=css")).StatusCode);
        Assert.Contains("everything in it", await Text(await Page($"/sites/{id:D}/delete-file?path=css")));
        Assert.DoesNotContain("everything in it", await Text(await Page($"/sites/{id:D}/delete-file?path=index.html")));
    }

    [Fact]
    public async Task A_stopped_upload_names_the_real_reason_and_how_many_files_were_written()
    {
        var id = await MakeSite("stop", "<p>x</p>");
        var small = new byte[] { 1, 2, 3 };
        // the second of three files is over the limit of a file: the first stays, the third is not tried
        var stopped = await Upload(id, ("files", "a.txt", small), ("files", "big.bin", new byte[51 * 1024 * 1024]), ("files", "c.txt", small));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, stopped.StatusCode);
        var html = await Text(stopped);
        Assert.Contains("größer als 50 MB", html);                 // the test client asks in German (html lang="de")
        Assert.Contains("Vorher hochgeladen: 1", html);
        Assert.Contains("big.bin", html);
        Assert.Equal(new[] { "a.txt", "index.html" }, (await PathsOf(id)).Order().ToArray());
    }

    [Fact]
    public async Task A_file_is_a_download_and_never_a_page_and_the_editor_keeps_line_breaks_as_LF()
    {
        var id = await MakeSite("dl", "<script>alert(1)</script>");
        var got = await Page($"/sites/{id:D}/download?path=index.html");
        Assert.Equal(HttpStatusCode.OK, got.StatusCode);
        Assert.Equal("application/octet-stream", got.Content.Headers.ContentType!.MediaType);
        Assert.StartsWith("attachment", got.Content.Headers.ContentDisposition!.ToString());
        Assert.Equal("nosniff", got.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("<script>alert(1)</script>", await Text(got));
        Assert.Equal(HttpStatusCode.BadRequest, (await Page($"/sites/{id:D}/download?path=../x")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Page($"/sites/{id:D}/download?path=nothing.html")).StatusCode);
        // without a session the file is not given
        var anonymous = await _kit.Client.GetAsync($"/sites/{id:D}/download?path=index.html");
        Assert.NotEqual(HttpStatusCode.OK, anonymous.StatusCode);
        Assert.DoesNotContain("alert(1)", await Text(anonymous));

        // the editor: the text in a textarea, saved with LF (a browser sends CR LF)
        var edit = await Text(await Page($"/sites/{id:D}/edit?path=index.html"));
        Assert.Contains("<textarea", edit);
        Assert.Contains("alert(1)", edit);
        Assert.Equal(HttpStatusCode.SeeOther, (await PostForm($"/sites/{id:D}/edit?path=index.html", ("text", "<p>a</p>\r\n<p>b</p>"))).StatusCode);
        var open = Ok(await Run(Svc<ReadSiteFile>(), new SitePath(id, "index.html")));
        Assert.Equal("<p>a</p>\n<p>b</p>", await File.ReadAllTextAsync(open.FullPath));
        // a picture is not edited as text
        Ok(await Run(Svc<WriteSiteFile>(), new SiteFileWrite(id, "logo.png", new MemoryStream([1, 2, 3]), 3)));
        Assert.Equal(HttpStatusCode.BadRequest, (await Page($"/sites/{id:D}/edit?path=logo.png")).StatusCode);
        // rename, move, new file, delete a file
        Assert.Equal(HttpStatusCode.SeeOther, (await PostForm($"/sites/{id:D}/move?path=logo.png", ("to", "img/logo.png"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PostForm($"/sites/{id:D}/move?path=img/logo.png", ("to", "../x"))).StatusCode);
        Assert.Equal(HttpStatusCode.SeeOther, (await PostForm($"/sites/{id:D}/new-file", ("path", "css/site.css"))).StatusCode);
        // a new file never replaces an existing one: the form comes again with the error and nothing changed
        var taken = await PostForm($"/sites/{id:D}/new-file", ("path", "index.html"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, taken.StatusCode);
        Assert.Equal("<p>a</p>\n<p>b</p>", await File.ReadAllTextAsync(Ok(await Run(Svc<ReadSiteFile>(), new SitePath(id, "index.html"))).FullPath));
        Assert.Equal(HttpStatusCode.SeeOther, (await PostForm($"/sites/{id:D}/delete-file?path=img/logo.png")).StatusCode);
        Assert.Equal(new[] { "css/site.css", "index.html" }, (await PathsOf(id)).Order().ToArray());
    }

    [Fact]
    public async Task Without_a_domain_publishing_is_refused_and_the_page_offers_no_button_only_the_way_to_the_settings()
    {
        await Settings("", "");
        var id = await MakeSite("nodomain", "<p>x</p>");
        Refused(await Run(Svc<PublishSite>(), id), "domain_none");
        Assert.Equal("draft", Ok(await Run(Svc<ReadSiteRow>(), id)).State);
        var html = await Text(await Page($"/sites/{id:D}"));
        Assert.DoesNotContain("value=\"publish\"", html);
        Assert.DoesNotContain("by hand", html);
        Assert.Contains("href=\"/settings\"", html);
        // with a domain it is offered and works, and the address is a link that opens in a new tab
        await Settings("example.com", "");
        Assert.Contains("value=\"publish\"", await Text(await Page($"/sites/{id:D}")));
        await Publish(id);
        var published = await Text(await Page($"/sites/{id:D}"));
        Assert.Contains("href=\"https://nodomain.example.com/\"", published);
        Assert.Contains("target=\"_blank\"", published);
    }

    [Fact]
    public async Task A_draft_page_says_one_line_and_no_route_and_a_published_one_without_the_proxy_app_shows_the_address_and_a_closed_hint()
    {
        await Settings("example.com", "");
        var id = await MakeSite("oneline", "<p>x</p>");
        var draft = await Text(await Page($"/sites/{id:D}"));
        Assert.Contains("Draft, only you can see it.", draft);
        Assert.DoesNotContain("No route", draft);
        Assert.DoesNotContain("by hand", draft);
        Assert.DoesNotContain("preview host", draft, StringComparison.OrdinalIgnoreCase);       // the settings page explains the preview host, not the site page (review U-5)
        Assert.DoesNotContain("root of its host", draft);

        await Publish(id);
        var published = await Text(await Page($"/sites/{id:D}"));
        Assert.Contains("Online at", published);
        Assert.Contains("href=\"https://oneline.example.com/\"", published);
        Assert.Contains("rel=\"noopener noreferrer\"", published);
        Assert.Contains("Add the route at the proxy by hand", published);
        Assert.Contains("<details", published);
        Assert.DoesNotContain("<details open", published);                                 // closed until the person opens it
        Assert.DoesNotContain("No route", published);
        Assert.DoesNotContain("Check now", published);
    }

    [Fact]
    public async Task A_published_site_whose_domain_was_emptied_says_so_in_its_own_sentence_and_not_that_publishing_needs_one()
    {
        var id = await MakeSite("emptied", "<p>x</p>");
        await Publish(id);
        await Settings("", "");
        var html = await Text(await Page($"/sites/{id:D}"));
        Assert.Contains("Online, but without an address", html);
        Assert.DoesNotContain("Publishing needs a domain", html);
        Assert.Contains("href=\"/settings\"", html);
    }

    [Theory]
    [InlineData("blog.example.com", "https://blog.example.com/")]
    [InlineData("blog.localhost", "http://blog.localhost/")]
    [InlineData("localhost", "http://localhost/")]
    [InlineData("blog.example.com:8081", "http://blog.example.com:8081/")]
    public void The_address_of_a_site_is_https_except_for_a_local_test(string host, string url) => Assert.Equal(url, SiteAddress.Url(host));

    [Fact]
    public async Task A_preview_host_with_a_port_is_refused_at_the_field()
    {
        var refused = await PostForm("/settings", ("do", "sites"), ("domain", "example.com"), ("previewHost", "preview.example.com:8081"), ("sitesTarget", ""));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Contains("keinen Port haben", await Text(refused));
        Assert.Equal("", Ok(await Run(Svc<ReadPagesSettings>(), default)).PreviewHost);
    }

    [Fact]
    public async Task The_delete_dialog_names_its_purpose_so_one_press_with_the_form_token_deletes_and_a_post_without_it_does_not()
    {
        var id = await MakeSite("gone", "<p>x</p>");
        var url = $"/sites/{id:D}/delete";
        var html = await Text(await Page(url));
        Assert.Contains("name=\"_confirms\" value=\"sites.delete\"", html);
        var token = System.Text.RegularExpressions.Regex.Match(html, "name=\"_token\" value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(token);

        HttpRequestMessage Press(bool withToken)
        {
            var fields = new List<KeyValuePair<string, string>> { new("_confirms", "sites.delete") };
            if (withToken) fields.Add(new("_token", token));
            var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(fields) };
            req.Headers.Add("Cookie", SessionCookie);
            req.Headers.Add("Origin", "http://localhost");
            req.Headers.Add("Sec-Fetch-Site", "same-origin");
            return req;
        }

        // without the form token nothing is deleted
        Assert.Equal(HttpStatusCode.Forbidden, (await _kit.Client.SendAsync(Press(false))).StatusCode);
        Ok(await Run(Svc<ReadSiteRow>(), id));

        // one press with the token deletes, no confirm page
        var done = await _kit.Client.SendAsync(Press(true));
        Assert.Equal(HttpStatusCode.SeeOther, done.StatusCode);
        Assert.Equal("/", done.Headers.Location!.OriginalString);
        Assert.False((await Run(Svc<ReadSiteRow>(), id)).Ok);
    }

    [Fact]
    public async Task Deleting_a_site_asks_really_first_and_the_site_stays()
    {
        var id = await MakeSite("keep", "<p>x</p>");
        var asked = await PostForm($"/sites/{id:D}/delete");
        // no press: the same page answers "Really?" (decision 762) with the purpose, and nothing is deleted
        Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
        Assert.Contains("value=\"sites.delete\"", await asked.Content.ReadAsStringAsync());
        Ok(await Run(Svc<ReadSiteRow>(), id));
        // the question page names the site
        Assert.Contains("keep", await Text(await Page($"/sites/{id:D}/delete")));
        // another person's site is not found
        var (_, other) = await _kit.AddPersonAsync("other", "admin");
        var req = new HttpRequestMessage(HttpMethod.Get, $"/sites/{id:D}");
        req.Headers.Add("Cookie", Cookies.SessionName(new AppId(PagesHost.AppIdValue), https: false) + "=" + other);
        Assert.Equal(HttpStatusCode.NotFound, (await _kit.Client.SendAsync(req)).StatusCode);
    }

    [Fact]
    public async Task The_route_part_is_the_same_markup_and_the_route_job_tells_the_live_region_after_a_change()
    {
        await SetUpProxy();
        var id = await MakeSite("live", "<p>x</p>");
        await Publish(id);
        var part = await Page($"/sites/{id:D}/route", partHeader: "1");
        Assert.Equal(HttpStatusCode.OK, part.StatusCode);
        var fragment = await Text(part);
        Assert.Contains("class=\"route\"", fragment);
        Assert.DoesNotContain("<html", fragment);
        var whole = await Text(await Page($"/sites/{id:D}"));
        Assert.Contains(fragment.Trim(), whole);                                             // the region's inside is exactly the part's answer

        // the job writes a state of the route: the open pages are told (a region event on the topic of the stream)
        using var listening = Svc<LiveHub>().Subscribe(RouteLive.Topic);
        using var job = new RouteJob(Svc<RouteEngine>(), Svc<RouteSignal>(), Svc<RouteStore>(), Svc<LiveHub>(), NullLogger<RouteJob>.Instance);
        await job.StartAsync(CancellationToken.None);
        try
        {
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var heard = await listening.Reader.ReadAsync(wait.Token);
            Assert.Equal((LiveRegion.EventName, RouteLive.Region), (heard.Name, heard.Data));
        }
        finally { await job.StopAsync(CancellationToken.None); }
    }

    [Fact]
    public async Task A_refused_route_shows_its_reason_and_the_button_to_ask_again_and_a_waiting_one_shows_check_now()
    {
        await SetUpProxy();
        _proxy.Refuse["bad.example.com"] = "not_in_grant";
        var bad = await MakeSite("bad", "<p>x</p>");
        await Publish(bad);
        await Pump();
        var refused = await Text(await Page($"/sites/{bad:D}"));
        Assert.Contains("grant does not list this domain", refused);                              // the reason, in words
        Assert.Contains("value=\"ask\"", refused);                                                 // "Ask again" is a button that posts
        Assert.DoesNotContain(FakeProxy.Key, refused);

        var waiting = await MakeSite("wait", "<p>x</p>");
        await Publish(waiting);
        await Pump();
        var page = await Text(await Page($"/sites/{waiting:D}"));
        Assert.Contains("value=\"check\"", page);                                                  // "Check now" without script
        Assert.Equal(HttpStatusCode.SeeOther, (await PostForm($"/sites/{waiting:D}", ("do", "check"))).StatusCode);
        Assert.Equal(HttpStatusCode.SeeOther, (await PostForm($"/sites/{bad:D}", ("do", "ask"))).StatusCode);
    }

    [Fact]
    public async Task The_settings_page_saves_the_sites_the_proxy_and_the_key_and_never_shows_the_key()
    {
        Assert.Equal(HttpStatusCode.SeeOther, (await PostForm("/settings", ("do", "sites"), ("domain", "example.com"), ("previewHost", "preview.example.com"), ("sitesTarget", ""))).StatusCode);
        Assert.Equal("example.com", Ok(await Run(Svc<ReadPagesSettings>(), default)).Domain);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PostForm("/settings", ("do", "sites"), ("domain", "not a host"))).StatusCode);
        Assert.Equal(HttpStatusCode.SeeOther, (await PostForm("/settings", ("do", "proxy"), ("url", FakeProxy.Address))).StatusCode);
        // the key is a step-up of its own: a post without the press answers "Really?" on the same page and nothing is saved
        var key = await PostForm("/settings", ("do", "key"), ("key", FakeProxy.Key));
        Assert.Equal(HttpStatusCode.OK, key.StatusCode);
        Assert.False(Ok(await Run(Svc<ReadProxySettings>(), default)).KeySet);
        Ok(await Run(Svc<ChangeProxyKey>(), new ProxyKeyRequest(FakeProxy.Key)));
        var shown = await Text(await Page("/settings"));
        Assert.DoesNotContain(FakeProxy.Key, shown);
        Assert.Contains("Key set", shown);
        // switched on, the test says how many routes are in use
        Assert.Equal(HttpStatusCode.SeeOther, (await PostForm("/settings", ("do", "proxy"), ("url", FakeProxy.Address), ("enabled", "1"))).StatusCode);
        Assert.Equal(HttpStatusCode.SeeOther, (await PostForm("/settings", ("do", "test"))).StatusCode);
    }
}
