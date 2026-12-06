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

    private T Svc<T>() where T : notnull => _kit.App.Services.GetRequiredService<T>();
    private SiteFolders Folders => Svc<SiteFolders>();
    private NpgsqlDataSource Db => Svc<NpgsqlDataSource>();
    private string Disk(string rel) => Path.Combine(Folders.Of(_site), rel.Replace('/', Path.DirectorySeparatorChar));

    public async ValueTask InitializeAsync()
    {
        _kit = await AppKit.StartAsync(background: false);
        var (person, _) = await _kit.AddPersonAsync("mover", "admin");
        _site = (await Svc<SiteStore>().CreateAsync(person, "move-test")).Value!.Id;
    }

    public async ValueTask DisposeAsync() => await _kit.DisposeAsync();

    private async Task Put(string path, string text)
    {
        using var body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text));
        Assert.True((await Svc<SiteFileStore>().WriteAsync(_site, path, body, body.Length)).Ok);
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
        Assert.True((await Svc<SiteFileStore>().MoveAsync(_site, "a.html", "b/c.html")).Ok);
        Assert.Equal(["b/c.html", "index.html"], await Booked());
        Assert.Equal("hello", File.ReadAllText(Disk("b/c.html")));
        Assert.False(File.Exists(Disk("a.html")));
    }

    [Fact]
    public async Task A_move_the_disk_refuses_puts_the_booking_back()
    {
        await Put("a.html", "hello");
        File.WriteAllText(Disk("b.html"), "stray");          // on disk, not booked: the move cannot overwrite it
        await Assert.ThrowsAnyAsync<IOException>(() => Svc<SiteFileStore>().MoveAsync(_site, "a.html", "b.html"));
        Assert.Equal(["a.html", "index.html"], await Booked());
        Assert.Equal("hello", File.ReadAllText(Disk("a.html")));
    }

    [Fact]
    public async Task A_crash_after_the_booking_and_before_the_file_keeps_the_file()
    {
        await Put("a.html", "hello");
        await BookOnly("a.html", "b.html");
        await Repair();
        var open = await Svc<SiteFileStore>().OpenAsync(_site, "a.html");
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
        var open = await Svc<SiteFileStore>().OpenAsync(_site, "b.html");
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
