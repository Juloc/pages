using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Base.Core;
using Base.Service;
using Pages.Sites;

namespace Pages.Tests;

/// <summary>One ZIP file on the upload box: it lands like the chosen folder, as one state, and a refused one changes nothing.</summary>
public sealed partial class PipelineTests
{
    private static byte[] Zip(params (string Name, byte[] Bytes)[] files) => Zip(null, files);

    private static byte[] Zip(Action<ZipArchive>? also, params (string Name, byte[] Bytes)[] files)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, bytes) in files)
            {
                using var to = archive.CreateEntry(name).Open();
                to.Write(bytes);
            }
            also?.Invoke(archive);
        }
        return memory.ToArray();
    }

    private static byte[] B(string text) => Encoding.UTF8.GetBytes(text);

    // the "encrypted" mark of the first entry, in the list at the end of the archive
    private static byte[] Encrypted(byte[] zip)
    {
        var at = zip.AsSpan().IndexOf("PK\u0001\u0002"u8);
        zip[at + 8] |= 1;
        return zip;
    }

    private Task<HttpResponseMessage> UploadZip(Guid site, byte[] zip) => Upload(site, ("files", "site.zip", zip));

    private int FilesOnDisk(Guid site) => Directory.EnumerateFiles(Svc<SiteFolders>().Of(site), "*", SearchOption.AllDirectories).Count();

    [Fact]
    public async Task A_zip_lands_with_its_folders_without_the_top_folder_and_the_dot_files_as_one_state_that_the_undo_takes_back()
    {
        var site = await MakeSite("zip", "<h1>old</h1>");
        await Put(site, "keep.txt", "stays");
        await Put(site, "css/a.css", "old{}");
        var before = DiskHashes(site);
        var states = (await States(site)).Count;

        var done = await UploadZip(site, Zip(("my/index.html", B("<h1>new</h1>")), ("my/css/a.css", B("new{}")), ("my/img/deep/x.png", [1, 2, 3]),
            ("my/.env", B("secret")), ("my/.git/config", B("x")), ("__MACOSX/my/._index.html", B("x"))));
        Assert.Equal(HttpStatusCode.SeeOther, done.StatusCode);
        Assert.Equal(["css/a.css", "img/deep/x.png", "index.html", "keep.txt"], (await PathsOf(site)).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal("<h1>new</h1>", await File.ReadAllTextAsync(Path.Combine(Svc<SiteFolders>().Of(site), "index.html")));
        Assert.Equal(4, FilesOnDisk(site));
        var after = await States(site);
        Assert.Equal(states + 1, after.Count);
        Assert.Equal((1, 2, 0), (after[0].Added, after[0].Changed, after[0].Removed));

        Ok(await Run(Svc<UndoSiteChange>(), after[0].Id));
        Assert.Equal(before, DiskHashes(site));
        Assert.Equal(before, await IndexHashes(site));
    }

    [Fact]
    public async Task A_refused_zip_changes_nothing_and_the_page_names_the_reason_and_the_file()
    {
        var site = await MakeSite("zipbad", "<h1>old</h1>");
        await Put(site, "css/a.css", "body{}");
        var (disk, index, states) = (DiskHashes(site), await IndexHashes(site), (await States(site)).Count);
        var fine = ("index.html", B("<h1>new</h1>"));
        var link = Zip(a =>
        {
            var entry = a.CreateEntry("shortcut");
            entry.ExternalAttributes = unchecked((int)0xA1FF0000);
            using var to = entry.Open();
            to.Write("/etc/passwd"u8);
        }, fine);
        (string Case, byte[] Zip, string[] Says)[] cases =
        [
            ("way out", Zip(fine, ("../x", B("x"))), ["../x: ", "Pfad, der nicht erlaubt ist"]),
            ("a name a site does not take", Zip(fine, ("a /b.txt", B("x"))), ["a /b.txt: ", "Pfad, der nicht erlaubt ist"]),
            ("link", link, ["shortcut: ", "Verknüpfung"]),
            ("encrypted", Encrypted(Zip(("locked.txt", B("x")), fine)), ["locked.txt: ", "verschlüsselte Datei"]),
            ("bomb", Zip(fine, ("zeros.bin", new byte[5_000_000])), ["zeros.bin: ", "unverhältnismäßig"]),
            ("too many", Zip([.. Enumerable.Range(0, 501).Select(i => ($"f{i}.txt", B("x")))]), ["Zu viele Dateien."]),
            ("a file where a folder is", Zip(fine, ("css", B("x"))), ["css: ", "nicht gleich heißen"]),
            ("no zip", B("hello"), ["keine lesbare ZIP-Datei"]),
        ];
        foreach (var (name, zip, says) in cases)
        {
            var refused = await UploadZip(site, zip);
            Assert.True(refused.StatusCode == HttpStatusCode.UnprocessableEntity, $"{name}: {refused.StatusCode}");
            var html = await Text(refused);
            Assert.Contains("Nichts wurde geändert.", html);
            foreach (var text in says) Assert.Contains(text, html);
            Assert.Equal(disk, DiskHashes(site));
            Assert.Equal(disk.Count, FilesOnDisk(site));               // no temporary file either
            Assert.Equal(index, await IndexHashes(site));
            Assert.Equal(states, (await States(site)).Count);
        }
    }

    [Fact]
    public async Task A_zip_over_the_limit_of_the_site_writes_none_of_its_files()
    {
        var site = await MakeSite("zipfull", "<h1>old</h1>");
        var full = new byte[49_000_000];
        for (var i = 0; i < 4; i++) await Put(site, $"big{i}.bin", full);
        var (disk, states) = (DiskHashes(site), (await States(site)).Count);
        var noise = new byte[5_000_000];
        new Random(1).NextBytes(noise);                               // does not shrink, so the ratio is not what stops it

        var refused = await UploadZip(site, Zip(("small.txt", B("x")), ("more.bin", noise)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        var html = await Text(refused);
        Assert.Contains("more.bin: ", html);
        Assert.Contains("größer als 200 MB", html);
        Assert.Equal(disk, DiskHashes(site));
        Assert.Equal(states, (await States(site)).Count);
    }

    [Fact]
    public async Task A_zip_beside_other_files_or_inside_a_folder_stays_a_file_and_another_person_cannot_send_one()
    {
        var site = await MakeSite("zipfile", "<p>x</p>");
        var zip = Zip(("a.txt", B("a")));
        Assert.Equal(HttpStatusCode.SeeOther, (await Upload(site, ("files", "pack.zip", zip), ("files", "b.txt", B("b")))).StatusCode);
        Assert.Equal(HttpStatusCode.SeeOther, (await Upload(site, ("files", "folder/inside.zip", zip))).StatusCode);
        Assert.Equal(["b.txt", "index.html", "inside.zip", "pack.zip"], (await PathsOf(site)).Order(StringComparer.Ordinal).ToArray());

        var (_, theirs) = await _kit.AddPersonAsync("other", "admin");
        var disk = DiskHashes(site);
        var form = new MultipartFormDataContent { { new ByteArrayContent(zip), "files", "site.zip" } };
        var req = new HttpRequestMessage(HttpMethod.Post, $"/sites/{site:D}/upload") { Content = form };
        req.Headers.Add("Cookie", Cookies.SessionName(new AppId(PagesHost.AppIdValue), https: false) + "=" + theirs);
        req.Headers.Add("Origin", "http://localhost");
        req.Headers.Add("X-Base", "1");
        req.Headers.Add("Sec-Fetch-Site", "same-origin");
        Assert.Equal(HttpStatusCode.NotFound, (await _kit.Client.SendAsync(req)).StatusCode);
        Assert.Equal(disk, DiskHashes(site));
    }

    [Fact]
    public async Task A_zip_is_sent_by_the_form_of_the_page_without_script()
    {
        var site = await MakeSite("zipform", "<p>x</p>");
        var html = await Text(await Page($"/sites/{site:D}"));
        Assert.Contains("ZIP", html);
        var token = Regex.Match(html, "<form class=\"drop-form\"[^>]*><input type=\"hidden\" name=\"([^\"]+)\" value=\"([^\"]+)\"");
        Assert.True(token.Success);
        var form = new MultipartFormDataContent { { new StringContent(token.Groups[2].Value), token.Groups[1].Value }, { new ByteArrayContent(Zip(("a.txt", B("a")))), "files", "site.zip" } };
        var req = new HttpRequestMessage(HttpMethod.Post, $"/sites/{site:D}/upload") { Content = form };
        req.Headers.Add("Cookie", SessionCookie);
        req.Headers.Add("Origin", "http://localhost");
        req.Headers.Add("Sec-Fetch-Site", "same-origin");
        Assert.Equal(HttpStatusCode.SeeOther, (await _kit.Client.SendAsync(req)).StatusCode);
        Assert.Contains("a.txt", await PathsOf(site));
    }
}
