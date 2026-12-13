using Base.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Pages.Sites;

namespace Pages.Tests;

/// <summary>
/// A rename or move of a file against a real database and folder, and the start-up repair after a crash in the middle of one (the bookings and the files of a
/// site must never part so that the repair loses the file). Needs BASE_TEST_DB (scripts/test.sh starts a throwaway PostgreSQL).
/// </summary>
public sealed class SiteMoveTests : IAsyncLifetime
{
    private AppKit _kit = null!;
    private Guid _site;
    private Guid _user;

    private T Svc<T>() where T : notnull => _kit.App.Services.GetRequiredService<T>();
    private SiteFolders Folders => Svc<SiteFolders>();
    private NpgsqlDataSource Db => Svc<NpgsqlDataSource>();
    private string Disk(string rel) => Path.Combine(Folders.Of(_site), rel.Replace('/', Path.DirectorySeparatorChar));

    public async ValueTask InitializeAsync()
    {
        _kit = await AppKit.StartAsync(background: false);
        var (person, _) = await _kit.AddPersonAsync("mover", "admin");
        _user = person;
        _site = (await Svc<SiteStore>().CreateAsync(person, "move-test")).Value!.Id;
    }

    public async ValueTask DisposeAsync() => await _kit.DisposeAsync();

    private async Task Put(string path, string text)
    {
        using var body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text));
        Assert.True((await Svc<SiteFileStore>().WriteAsync(_user, _site, path, body, body.Length)).Ok);
    }

    private Task<List<string>> Booked() => Db.QueryAsync("select path from site_files where site_id = $1 order by path", r => r.GetString(0), default, _site);

    // what a crash leaves after the booking moved and before the file did (the order of MoveAsync now)
    private Task BookOnly(string from, string to) =>
        Db.ExecAsync("update site_files set path = $3 || substr(path, length($2) + 1) where site_id = $1 and (path = $2 or path like $2 || '/%')", default, _site, from, to);

    private Task Repair() => SiteRepair.RunAsync(Db, Folders, TimeProvider.System, NullLogger.Instance);

    private string[] Quarantined() => Directory.Exists(Folders.Quarantine) ? Directory.GetFiles(Folders.Quarantine, "*", SearchOption.AllDirectories) : [];

    [Fact]
    public async Task A_move_moves_the_booking_and_the_file()
    {
        await Put("a.html", "hello");
        Assert.True((await Svc<SiteFileStore>().MoveAsync(_user, _site, "a.html", "b/c.html")).Ok);
        Assert.Equal(["b/c.html", "index.html"], await Booked());
        Assert.Equal("hello", File.ReadAllText(Disk("b/c.html")));
        Assert.False(File.Exists(Disk("a.html")));
    }

    [Fact]
    public async Task A_move_the_disk_refuses_puts_the_booking_back()
    {
        await Put("a.html", "hello");
        File.WriteAllText(Disk("b.html"), "stray");          // on disk, not booked: the move cannot overwrite it
        var moved = await Svc<SiteFileStore>().MoveAsync(_user, _site, "a.html", "b.html");
        Assert.Equal("path_conflict", moved.Error!.Code);
        Assert.Equal(["a.html", "index.html"], await Booked());
        Assert.Equal("hello", File.ReadAllText(Disk("a.html")));
    }

    [Fact]
    public async Task A_write_that_stops_at_a_limit_leaves_no_folder_behind()
    {
        using var body = new MemoryStream(new byte[51 * 1024 * 1024]);
        var big = await Svc<SiteFileStore>().WriteAsync(_user, _site, "docs/a.png", body, null);
        Assert.Equal("file_too_large", big.Error!.Code);
        Assert.False(Directory.Exists(Disk("docs")));
    }

    [Fact]
    public async Task An_empty_stray_folder_at_the_target_is_cleared_and_a_full_one_is_a_conflict()
    {
        await Put("img/a.png", "x");
        Directory.CreateDirectory(Disk("docs"));
        Assert.True((await Svc<SiteFileStore>().MoveAsync(_user, _site, "img", "docs")).Ok);
        Assert.Equal(["docs/a.png", "index.html"], await Booked());
        await Put("other/b.png", "y");
        Directory.CreateDirectory(Disk("full"));
        File.WriteAllText(Disk("full/stray.txt"), "s");
        Assert.Equal("path_conflict", (await Svc<SiteFileStore>().MoveAsync(_user, _site, "other", "full")).Error!.Code);
        Assert.Equal(["docs/a.png", "index.html", "other/b.png"], await Booked());
    }

    [Fact]
    public async Task An_overwrite_whose_commit_fails_leaves_the_old_file_and_the_old_row()
    {
        await Put("a.html", "old");
        await Db.ExecAsync("create function fail_totals() returns trigger language plpgsql as $$ begin raise exception 'no'; end $$", default);
        await Db.ExecAsync("create trigger fail_totals before update on sites for each row execute function fail_totals()", default);
        using var body = new MemoryStream("new content"u8.ToArray());
        await Assert.ThrowsAnyAsync<Exception>(() => Svc<SiteFileStore>().WriteAsync(_user, _site, "a.html", body, body.Length));
        Assert.Equal("old", File.ReadAllText(Disk("a.html")));
        Assert.Equal(3, (await Db.QueryAsync("select bytes from site_files where site_id = $1 and path = 'a.html'", r => r.GetInt64(0), default, _site))[0]);
        Assert.Equal(["a.html", "index.html"], Directory.GetFiles(Folders.Of(_site)).Select(Path.GetFileName).Order().ToArray());
    }

    [Fact]
    public async Task A_file_renamed_from_html_to_png_opens_with_the_picture_type()
    {
        await Put("x.html", "<p>x</p>");
        Assert.True((await Svc<SiteFileStore>().MoveAsync(_user, _site, "x.html", "x.png")).Ok);
        Assert.Equal("image/png", (await Svc<SiteFileStore>().OpenAsync(_user, _site, "x.png"))!.Value.File.Type);
    }

    [Fact]
    public async Task A_crash_in_the_middle_of_an_overwrite_puts_the_old_file_back()
    {
        await Put("a.html", "old");
        File.Move(Disk("a.html"), Disk(".old-abc"));          // the old file set aside, the commit never came
        await Repair();
        Assert.Equal("old", File.ReadAllText(Disk("a.html")));
        Assert.False(File.Exists(Disk(".old-abc")));
        Assert.Empty(Quarantined());
    }

    [Fact]
    public async Task A_crash_after_the_booking_and_before_the_file_keeps_the_file()
    {
        await Put("a.html", "hello");
        await BookOnly("a.html", "b.html");
        await Repair();
        var open = await Svc<SiteFileStore>().OpenAsync(_user, _site, "a.html");
        Assert.NotNull(open);
        Assert.Equal("hello", File.ReadAllText(open.Value.FullPath));
        Assert.Equal(["a.html", "index.html"], await Booked());
        Assert.Empty(Quarantined());
    }

    [Fact]
    public async Task A_crash_after_the_file_and_before_the_booking_keeps_the_file()
    {
        await Put("a.html", "hello");
        File.Move(Disk("a.html"), Disk("b.html"));          // the order of MoveAsync before the fix: the file moved, the commit never came
        await Repair();
        var open = await Svc<SiteFileStore>().OpenAsync(_user, _site, "b.html");
        Assert.NotNull(open);
        Assert.Equal("hello", File.ReadAllText(open.Value.FullPath));
        Assert.Equal(["b.html", "index.html"], await Booked());
    }

    [Fact]
    public async Task A_folder_cut_in_two_is_healed_file_by_file_also_with_equal_content()
    {
        await Put("old/a.css", "same");
        await Put("old/b.css", "same");
        await Put("old/c.js", "other");
        await BookOnly("old", "new");
        await Repair();
        Assert.Equal(["index.html", "old/a.css", "old/b.css", "old/c.js"], await Booked());
        Assert.Equal("other", File.ReadAllText(Disk("old/c.js")));
        Assert.Empty(Quarantined());
        var totals = await Db.QueryAsync("select files from sites where id = $1", r => r.GetInt32(0), default, _site);
        Assert.Equal(4, totals[0]);
    }

    [Fact]
    public async Task A_file_nobody_booked_goes_to_the_quarantine_and_is_not_deleted()
    {
        File.WriteAllText(Disk("stray.bin"), "keep me");
        await Repair();
        var kept = Assert.Single(Quarantined());
        Assert.Equal("keep me", File.ReadAllText(kept));
        Assert.EndsWith(Path.Combine(_site.ToString("N"), "stray.bin"), kept);
        Assert.False(File.Exists(Disk("stray.bin")));
        Assert.Equal(["index.html"], await Booked());
    }
}
