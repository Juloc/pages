using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Base.Data;
using Base.Service;
using Npgsql;
using Pages.Sites;

namespace Pages.Tests;

/// <summary>
/// The saved states of a site: every change saves one, an undo and a restore bring files back byte for byte, a person never meets the states of another, and the retention keeps what it must.
/// </summary>
public sealed partial class PipelineTests
{
    /// <summary>The files of a site as they are on the disk: path to SHA-256 (the hidden temporary files of the store left out).</summary>
    private Dictionary<string, string> DiskHashes(Guid site)
    {
        var root = Svc<SiteFolders>().Of(site);
        return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => !Path.GetFileName(f).StartsWith('.'))
            .ToDictionary(f => Path.GetRelativePath(root, f).Replace('\\', '/'), f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));
    }

    private async Task<Dictionary<string, string>> IndexHashes(Guid site) =>
        (await Svc<NpgsqlDataSource>().QueryAsync("select path, sha256 from site_files where site_id = $1", r => (r.GetString(0), Convert.ToHexString(r.GetFieldValue<byte[]>(1))), default, site)).ToDictionary(x => x.Item1, x => x.Item2);

    private async Task Put(Guid site, string path, byte[] bytes, Guid? person = null) =>
        Ok(await Run(Svc<SaveSiteFile>(), new SiteFileWrite(site, path, new MemoryStream(bytes), bytes.Length), person: person));

    private Task Put(Guid site, string path, string text, Guid? person = null) => Put(site, path, Encoding.UTF8.GetBytes(text), person);

    private async Task<ReplaceOutcome> ReplaceWith(Guid site, params (string Path, string Text)[] files) =>
        Ok(await Run(Svc<ReplaceSiteFiles>(), new ReplaceFiles(site, [.. files.Select(f => new ReplaceFile(f.Path, f.Text))])));

    private async Task<IReadOnlyList<SiteState>> States(Guid site, Guid? person = null) => Ok(await Run(Svc<ReadSiteVersions>(), site, person: person));

    [Fact]
    public async Task A_replace_then_undo_gives_back_the_same_files_byte_for_byte_and_a_second_undo_is_refused()
    {
        var site = await MakeSite("blog", "<h1>old</h1>");
        await Put(site, "css/a.css", "body{}");
        await Put(site, "img/dot.bin", [0, 1, 2, 250, 255]);
        await Put(site, "gone.txt", "bye");
        var before = DiskHashes(site);

        var replaced = await ReplaceWith(site, ("index.html", "<h1>new</h1>"), ("extra/new.txt", "n"));
        Assert.NotNull(replaced.Id);
        Assert.Equal(["extra/new.txt", "index.html"], await PathsOf(site));
        Assert.Equal(3, replaced.Removed);

        var undone = Ok(await Run(Svc<UndoSiteChange>(), replaced.Id!.Value));
        Assert.NotNull(undone.Id);
        Assert.Equal(before, DiskHashes(site));                    // the same paths with the same bytes, nothing left over
        Assert.Equal(before, await IndexHashes(site));
        Assert.Equal(before.Keys.Order(), await PathsOf(site));
        var siteRow = Ok(await Run(Svc<ReadSiteRow>(), site));
        Assert.Equal(before.Count, siteRow.Files);

        // the same change cannot be undone again: the site is not as that change left it; it never flips back and forth
        var again = await Run(Svc<UndoSiteChange>(), replaced.Id!.Value);
        Refused(again, "site.changed_since");
        Assert.Equal(before, DiskHashes(site));

        // the undo is a state of its own and can be undone: the replaced files come back
        Ok(await Run(Svc<UndoSiteChange>(), undone.Id!.Value));
        Assert.Equal(["extra/new.txt", "index.html"], await PathsOf(site));
        Assert.Equal("<h1>new</h1>", await File.ReadAllTextAsync(Path.Combine(Svc<SiteFolders>().Of(site), "index.html")));
    }

    [Fact]
    public async Task The_first_change_of_a_site_saves_its_files_as_a_first_state_and_a_write_that_changes_nothing_saves_nothing()
    {
        var site = Ok(await Run(Svc<CreateSite>(), new SiteRequest("fresh"))).Id;
        Assert.Empty(await States(site));
        var template = File.ReadAllText(Path.Combine(Svc<SiteFolders>().Of(site), "index.html"));
        await Put(site, "index.html", template);                   // the same content: nothing changed
        Assert.Empty(await States(site));
        await Put(site, "a.txt", "a");
        var states = await States(site);
        Assert.Equal(["page", "initial"], states.Select(s => s.Via));
        Assert.Equal((1, 0, 0), (states[0].Added, states[0].Changed, states[0].Removed));
        Assert.Equal(2, states[0].Files);
        Assert.Equal(1, states[1].Files);
        // an identical replace saves no state and names no id
        var same = await ReplaceWith(site, ("a.txt", "a"), ("index.html", template));
        Assert.Null(same.Id);
        Assert.Equal(2, (await States(site)).Count);
    }

    [Fact]
    public async Task An_upload_a_move_and_a_delete_are_one_state_each_and_the_undo_of_a_delete_brings_the_file_back()
    {
        var site = await MakeSite("blog", "<h1>x</h1>");
        UploadItem Item(string p, string t) { var b = Encoding.UTF8.GetBytes(t); return new UploadItem(p, () => new MemoryStream(b), b.Length, false); }
        Ok(await Run(Svc<UploadSiteFiles>(), new SiteUpload(site, [Item("a.txt", "A"), Item("b.txt", "B"), Item("c/d.txt", "D")])));
        var s1 = await States(site);
        Assert.Equal("page", s1[0].Via);
        Assert.Equal(3, s1[0].Added);                              // three files, ONE state
        var before = await States(site);

        Ok(await Run(Svc<MoveSiteFile>(), new MoveRequest(site, "a.txt", "z/a.txt")));
        Assert.Equal(before.Count + 1, (await States(site)).Count);
        Ok(await Run(Svc<DeleteSiteFile>(), new SitePath(site, "c")));
        var states = await States(site);
        Assert.Equal(before.Count + 2, states.Count);
        Assert.Equal((0, 0, 1), (states[0].Added, states[0].Changed, states[0].Removed));
        Assert.False(File.Exists(Path.Combine(Svc<SiteFolders>().Of(site), "c", "d.txt")));

        Ok(await Run(Svc<UndoSiteChange>(), states[0].Id));
        Assert.Equal("D", await File.ReadAllTextAsync(Path.Combine(Svc<SiteFolders>().Of(site), "c", "d.txt")));
        Assert.Contains("z/a.txt", await PathsOf(site));
        // the change shown for the delete
        var change = Ok(await Run(Svc<ReadSiteChange>(), states[0].Id));
        Assert.Equal(["c/d.txt"], change.Removed);
        Assert.Empty(change.Added);
    }

    [Fact]
    public async Task A_restore_brings_a_named_state_back_and_keeps_the_current_files_as_a_state()
    {
        var site = Ok(await Run(Svc<CreateSite>(), new SiteRequest("blog"))).Id;
        var template = await File.ReadAllTextAsync(Path.Combine(Svc<SiteFolders>().Of(site), "index.html"));
        await Put(site, "index.html", "v1");
        await Put(site, "p.txt", "one");
        var first = (await States(site)).Last();                  // "initial": the start page as it was
        await ReplaceWith(site, ("index.html", "v2"), ("q.txt", "q"));
        var now = DiskHashes(site);

        var back = Ok(await Run(Svc<RestoreSiteVersion>(), new RestoreVersion(site, first.Id)));
        Assert.Equal(["index.html"], await PathsOf(site));
        Assert.Equal(template, await File.ReadAllTextAsync(Path.Combine(Svc<SiteFolders>().Of(site), "index.html")));
        // and the files it replaced are one undo away
        Ok(await Run(Svc<UndoSiteChange>(), back.Id!.Value));
        Assert.Equal(now, DiskHashes(site));
        // restoring what the site already is changes nothing
        var latest = (await States(site))[0];
        var count = (await States(site)).Count;
        var none = Ok(await Run(Svc<RestoreSiteVersion>(), new RestoreVersion(site, latest.Id)));
        Assert.Null(none.Id);
        Assert.Equal(count, (await States(site)).Count);
        // the first state has nothing before it
        Refused(await Run(Svc<UndoSiteChange>(), first.Id), "site.nothing_before");
    }

    [Fact]
    public async Task Another_person_never_reads_or_undoes_the_states_of_a_site()
    {
        var site = await MakeSite("mine", "<h1>mine</h1>");
        var replaced = await ReplaceWith(site, ("index.html", "<h1>changed</h1>"));
        var states = await States(site);
        var (other, _) = await _kit.AddPersonAsync("other", "admin");
        var theirs = Ok(await Run(Svc<CreateSite>(), new SiteRequest("theirs"), person: other)).Id;
        await Put(theirs, "x.txt", "x", other);
        var disk = DiskHashes(site);

        Refused(await Run(Svc<ReadSiteVersions>(), site, person: other), "not_found");
        Refused(await Run(Svc<ReadSiteChange>(), replaced.Id!.Value, person: other), "not_found");
        Refused(await Run(Svc<UndoSiteChange>(), replaced.Id!.Value, person: other), "not_found");
        Refused(await Run(Svc<RestoreSiteVersion>(), new RestoreVersion(site, states.Last().Id), person: other), "not_found");
        // the other's own site with a state of mine: also not found
        Refused(await Run(Svc<RestoreSiteVersion>(), new RestoreVersion(theirs, states.Last().Id), person: other), "not_found");
        // the same answer as for a state that does not exist
        Refused(await Run(Svc<UndoSiteChange>(), Guid.NewGuid(), person: other), "not_found");
        Assert.Equal(disk, DiskHashes(site));
        Assert.Equal(states.Count, (await States(site)).Count);
        // and my own site's state does not fit another site of mine
        var second = await MakeSite("second", "s");
        Refused(await Run(Svc<RestoreSiteVersion>(), new RestoreVersion(second, states.Last().Id)), "not_found");
    }

    [Fact]
    public async Task A_replace_that_fails_midway_books_a_state_of_what_it_did_and_one_that_fails_at_once_books_none()
    {
        var site = await MakeSite("blog", "<h1>old</h1>");
        await Put(site, "a/b.txt", "ab");
        var states0 = (await States(site)).Count;
        // "a" is a folder: the first file is written, the second is refused
        var failed = await Run(Svc<ReplaceSiteFiles>(), new ReplaceFiles(site, [new ReplaceFile("x.txt", "x"), new ReplaceFile("a", "file where a folder is")]));
        Refused(failed, "path_conflict");
        Assert.Equal(["a/b.txt", "index.html", "x.txt"], await PathsOf(site));
        var states = await States(site);
        Assert.Equal(states0 + 1, states.Count);
        Assert.Equal("replace_site_files", states[0].Via);
        Assert.Equal((1, 0, 0), (states[0].Added, states[0].Changed, states[0].Removed));
        // the state is the files as they are now, and a restore of the one before takes the half-done replace back
        Assert.Equal(await IndexHashes(site), (await Svc<NpgsqlDataSource>().QueryAsync("select path, sha256 from site_version_files where version_id = $1", r => (r.GetString(0), Convert.ToHexString(r.GetFieldValue<byte[]>(1))), default, states[0].Id)).ToDictionary(x => x.Item1, x => x.Item2));
        Ok(await Run(Svc<UndoSiteChange>(), states[0].Id));
        Assert.Equal(["a/b.txt", "index.html"], await PathsOf(site));

        // refused at the first file: nothing was changed, no state
        var count = (await States(site)).Count;
        Refused(await Run(Svc<ReplaceSiteFiles>(), new ReplaceFiles(site, [new ReplaceFile("a", "file where a folder is")])), "path_conflict");
        Assert.Equal(count, (await States(site)).Count);
    }

    [Fact]
    public async Task The_retention_keeps_the_newest_twenty_and_every_state_of_thirty_days_and_never_a_content_a_state_still_uses()
    {
        var site = await MakeSite("blog", "<h1>x</h1>");
        var versions = Svc<SiteVersionStore>();
        // 26 states: p.txt gets "shared", then v1 to v21, then "shared" again, then "last" (the recent states use "shared" too)
        var contents = new List<string> { "shared" };
        contents.AddRange(Enumerable.Range(1, 21).Select(i => "v" + i));
        contents.AddRange(["shared", "last"]);
        foreach (var t in contents) await Put(site, "p.txt", t);
        var all = await States(site);
        Assert.Equal(contents.Count + 2, all.Count);               // each write one state, the write of the start page, and the first state of the site

        Assert.Equal(0, await versions.PruneAsync(site));          // all young: nothing goes
        Assert.Equal(all.Count, (await States(site)).Count);

        // some of the old ones are older than 30 days, but inside the newest twenty: they stay
        await Svc<NpgsqlDataSource>().ExecAsync("update site_versions set created_at = now() - interval '40 days' where site_id = $1 and id = any($2)", default, site, (object)all.Skip(all.Count - 8).Select(s => s.Id).ToArray());
        var removed = await versions.PruneAsync(site);
        Assert.Equal(all.Count - 20, removed);                     // the oldest few are outside the newest twenty and old
        Assert.Equal(all.Take(20).Select(s => s.Id), (await States(site)).Select(s => s.Id));

        // every content of a kept state is there: kept, or the live file
        var live = await IndexHashes(site);
        foreach (var state in await States(site))
            foreach (var (path, sha) in await Svc<NpgsqlDataSource>().QueryAsync("select path, sha256 from site_version_files where version_id = $1", r => (r.GetString(0), r.GetFieldValue<byte[]>(1)), default, state.Id))
                Assert.True(versions.HasContent(sha) || live.GetValueOrDefault(path) == Convert.ToHexString(sha), $"{path} in a kept state has no content");
        // "shared" is in the oldest (removed) states and in recent (kept) ones: still kept
        Assert.True(versions.HasContent(SHA256.HashData(Encoding.UTF8.GetBytes("shared"))));
        // "v1" was only used by removed states: gone
        Assert.False(versions.HasContent(SHA256.HashData(Encoding.UTF8.GetBytes("v1"))));

        // all old: only the newest twenty stay, whatever their age
        await Svc<NpgsqlDataSource>().ExecAsync("update site_versions set created_at = now() - interval '40 days' where site_id = $1", default, site);
        Assert.Equal(0, await versions.PruneAsync(site));
        Assert.Equal(20, (await States(site)).Count);
        // and the oldest of these can still be brought back
        var oldest = (await States(site)).Last();
        Ok(await Run(Svc<RestoreSiteVersion>(), new RestoreVersion(site, oldest.Id)));
    }

    [Fact]
    public async Task The_sweep_removes_only_contents_no_state_uses_and_a_deleted_site_takes_its_states_and_contents()
    {
        var site = await MakeSite("blog", "<h1>x</h1>");
        var versions = Svc<SiteVersionStore>();
        await Put(site, "p.txt", "one");
        await Put(site, "p.txt", "two");
        await Put(site, "p.txt", "three");
        var one = SHA256.HashData(Encoding.UTF8.GetBytes("one"));
        Assert.True(versions.HasContent(one));
        var folder = Svc<SiteFolders>().Versions;
        var stray = Path.Combine(folder, "ff", new string('f', 64));
        Directory.CreateDirectory(Path.GetDirectoryName(stray)!);
        await File.WriteAllTextAsync(stray, "nobody uses me");
        await versions.SweepAsync(TimeSpan.FromHours(1));
        Assert.True(File.Exists(stray));                           // too young to be touched (a change that is running may have just saved it)
        await versions.SweepAsync(TimeSpan.Zero);
        Assert.False(File.Exists(stray));
        Assert.True(versions.HasContent(one));                     // a state uses it

        Ok(await Run(Svc<DeleteSite>(), site));
        Assert.True(versions.HasContent(one));                     // the site is in the bin: its states stay
        Assert.Equal(1, await Svc<SiteStore>().PurgeBinAsync(DateTimeOffset.UtcNow.AddDays(31)));
        Assert.Equal(0, await Svc<NpgsqlDataSource>().ScalarAsync<long>("select count(*) from site_versions where site_id = $1", default, site));
        Assert.False(versions.HasContent(one));
        Assert.Empty(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task The_catalog_has_replace_routine_with_its_undo_and_the_undo_routine_too()
    {
        var replace = Svc<ReplaceSiteFiles>().Info;
        Assert.Equal(Danger.Routine, replace.Danger);
        Assert.Equal(typeof(UndoSiteChange), replace.Undo);
        foreach (var info in new[] { Svc<UndoSiteChange>().Info, Svc<RestoreSiteVersion>().Info })
        {
            Assert.Equal(Danger.Routine, info.Danger);
            Assert.Equal(Op.Write, info.Op);
            Assert.Equal(typeof(UndoSiteChange), info.Undo);
        }
        Assert.Equal(Op.Read, Svc<ReadSiteVersions>().Info.Op);
        Assert.Equal(Op.Read, Svc<ReadSiteChange>().Info.Op);

        var tools = await ToolList(await TokenOf(_admin));         // every tool, not only the main ones a list shows by default
        foreach (var name in new[] { "read_site_versions", "read_site_change", "undo_site_change", "restore_site_version", Replace }) Assert.Contains(name, tools.Keys);
        Assert.False(tools[Replace].GetProperty("annotations").GetProperty("destructiveHint").GetBoolean());
        Assert.False(tools["undo_site_change"].GetProperty("annotations").GetProperty("destructiveHint").GetBoolean());
        Assert.False(tools["undo_site_change"].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        Assert.True(tools["read_site_versions"].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
    }

    [Fact]
    public async Task A_replace_through_the_door_answers_with_the_id_of_its_state_which_undoes_it()
    {
        var site = await MakeSite("blog", "<h1>old</h1>");
        await Free(_admin, Replace);
        var token = await TokenOf(_admin);
        var done = await Tool(token, Replace, new { id = site, files = One("index.html", "<h1>new</h1>") });
        Assert.False(done.IsError, done.Text);
        var id = JsonDocument.Parse(done.Text).RootElement.GetProperty("id").GetGuid();
        Assert.Equal(id, (await States(site))[0].Id);
        var list = await Tool(token, "read_site_versions", new { id = site });
        Assert.False(list.IsError, list.Text);
        Assert.Contains(id.ToString(), list.Text);
        Ok(await Run(Svc<UndoSiteChange>(), id));                 // what the button of "what my AI did" runs, as the person
        Assert.Equal("<h1>old</h1>", await File.ReadAllTextAsync(Path.Combine(Svc<SiteFolders>().Of(site), "index.html")));
    }
}
