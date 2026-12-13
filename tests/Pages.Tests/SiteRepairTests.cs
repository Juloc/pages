using Pages.Sites;

namespace Pages.Tests;

public sealed class SiteRepairTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pages-repair-" + Guid.NewGuid().ToString("N"));
    public SiteRepairTests() => Directory.CreateDirectory(_root);
    public void Dispose() { try { Directory.Delete(_root, true); } catch { /* temp */ } }

    private string Put(Guid site, string rel, string text = "x")
    {
        var full = Path.Combine(_root, site.ToString("N"), rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        return full;
    }

    private static byte[] Sha(string text) => System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text));

    private static Dictionary<Guid, Dictionary<string, byte[]>> Index(Guid site, params string[] paths) =>
        new() { [site] = paths.ToDictionary(p => p, _ => Sha("x")) };

    [Fact]
    public void A_consistent_site_needs_nothing()
    {
        var a = Guid.NewGuid(); Put(a, "index.html"); Put(a, "css/a.css");
        var plan = SiteRepair.Make(_root, Index(a, "index.html", "css/a.css"));
        Assert.True(plan.Empty);
    }

    [Fact]
    public void Unbooked_files_and_upload_leftovers_go_to_the_quarantine_and_missing_files_are_dropped_from_the_index()
    {
        var a = Guid.NewGuid();
        Put(a, "index.html");
        var stray = Put(a, "big.bin", "other content");
        var temp = Put(a, "css/.upload-abc");
        var plan = SiteRepair.Make(_root, Index(a, "index.html", "gone.html"));
        Assert.Equivalent(new[] { stray, temp }, plan.QuarantineFiles);
        Assert.Equal([(a, "gone.html")], plan.DeleteRows);
        Assert.Empty(plan.HealRows);
        Assert.Empty(plan.QuarantineFolders);
    }

    [Fact]
    public void A_file_with_the_content_of_a_booking_without_a_file_takes_it_over()
    {
        var a = Guid.NewGuid();
        Put(a, "index.html");
        Put(a, "new/page.html", "moved");
        var index = Index(a, "index.html");
        index[a]["old/page.html"] = Sha("moved");
        var plan = SiteRepair.Make(_root, index);
        Assert.Equal([(a, "old/page.html", "new/page.html")], plan.HealRows);
        Assert.Empty(plan.QuarantineFiles);
        Assert.Empty(plan.DeleteRows);
    }

    private static Dictionary<Guid, Dictionary<string, byte[]>> One(Guid site, string content) =>
        new() { [site] = new() { ["dir/p.html"] = Sha(content) } };

    private string PutOld(Guid site, string rel, string text)
    {
        var dir = Path.GetDirectoryName(rel.Replace('/', Path.DirectorySeparatorChar)) ?? "";
        return Put(site, Path.Combine(dir, ".old-" + SiteRepair.OldTag(Path.GetFileName(rel)) + "-" + Guid.NewGuid().ToString("N")).Replace('\\', '/'), text);
    }

    [Fact]
    public void A_crash_before_the_commit_puts_the_old_file_back_and_shelves_the_new_one()
    {
        var a = Guid.NewGuid();
        Put(a, "dir/p.html", "new");
        var old = PutOld(a, "dir/p.html", "old");
        var plan = SiteRepair.Make(_root, One(a, "old"));
        Assert.Equal([(old, Path.Combine(_root, a.ToString("N"), "dir", "p.html"))], plan.RestoreFiles);
        Assert.Empty(plan.QuarantineFiles);
        Assert.Empty(plan.DeleteFiles);
    }

    [Fact]
    public void A_crash_after_the_commit_keeps_the_new_file_and_removes_the_old_copy()
    {
        var a = Guid.NewGuid();
        Put(a, "dir/p.html", "new");
        var old = PutOld(a, "dir/p.html", "old");
        var plan = SiteRepair.Make(_root, One(a, "new"));
        Assert.Equal([old], plan.DeleteFiles);
        Assert.Empty(plan.RestoreFiles);
        Assert.Empty(plan.QuarantineFiles);
    }

    [Fact]
    public void An_old_copy_that_matches_neither_version_goes_to_the_quarantine()
    {
        var a = Guid.NewGuid();
        Put(a, "dir/p.html", "new");
        var old = PutOld(a, "dir/p.html", "other");
        var plan = SiteRepair.Make(_root, One(a, "third"));
        Assert.Equal([old], plan.QuarantineFiles);
        Assert.Empty(plan.RestoreFiles);
        Assert.Empty(plan.DeleteFiles);
    }

    [Fact]
    public void An_upload_leftover_never_takes_over_a_booking()
    {
        var a = Guid.NewGuid();
        Put(a, "index.html");
        var temp = Put(a, ".upload-abc", "moved");
        var index = Index(a, "index.html");
        index[a]["gone.html"] = Sha("moved");
        var plan = SiteRepair.Make(_root, index);
        Assert.Empty(plan.HealRows);
        Assert.Equal([temp], plan.QuarantineFiles);
        Assert.Equal([(a, "gone.html")], plan.DeleteRows);
    }

    [Fact]
    public void The_folder_of_a_site_that_is_gone_goes_to_the_quarantine_and_a_site_without_a_folder_loses_its_rows()
    {
        var gone = Guid.NewGuid(); Put(gone, "index.html");
        var nofolder = Guid.NewGuid();
        var healthy = Guid.NewGuid(); Put(healthy, "index.html");   // beside a healthy site: the guard of a missing root does not apply
        var index = Index(nofolder, "index.html"); index[healthy] = new() { ["index.html"] = Sha("x") };
        var plan = SiteRepair.Make(_root, index);
        Assert.Equal([Path.Combine(_root, gone.ToString("N"))], plan.QuarantineFolders);
        Assert.Equal([(nofolder, "index.html")], plan.DeleteRows);
    }

    [Fact]
    public void A_missing_root_with_bookings_plans_nothing()
    {
        var a = Guid.NewGuid();
        var plan = SiteRepair.Make(Path.Combine(_root, "not-there"), Index(a, "index.html"));
        Assert.True(plan.Empty);
    }

    [Fact]
    public void A_root_without_any_of_the_booked_folders_plans_nothing()
    {
        var gone = Guid.NewGuid(); Put(gone, "index.html");
        var plan = SiteRepair.Make(_root, Index(Guid.NewGuid(), "index.html"));
        Assert.True(plan.Empty);
    }

    [Fact]
    public void A_link_inside_a_site_folder_is_neither_followed_nor_removed()
    {
        var a = Guid.NewGuid(); Put(a, "index.html");
        var outside = Path.Combine(_root, "outside.txt"); File.WriteAllText(outside, "keep");
        File.CreateSymbolicLink(Path.Combine(_root, a.ToString("N"), "link.txt"), outside);
        var plan = SiteRepair.Make(_root, Index(a, "index.html"));
        Assert.True(plan.Empty);
    }

    [Fact]
    public void A_path_through_a_link_is_not_resolved()
    {
        var folder = Path.Combine(_root, "site"); Directory.CreateDirectory(Path.Combine(folder, "real"));
        File.WriteAllText(Path.Combine(folder, "real", "a.txt"), "a");
        var outside = Path.Combine(_root, "outside"); Directory.CreateDirectory(outside); File.WriteAllText(Path.Combine(outside, "s.txt"), "secret");
        File.CreateSymbolicLink(Path.Combine(folder, "dir-link"), outside);
        File.CreateSymbolicLink(Path.Combine(folder, "file-link.txt"), Path.Combine(outside, "s.txt"));
        Assert.NotNull(SitePaths.ResolveReal(folder, "real/a.txt"));
        Assert.Null(SitePaths.ResolveReal(folder, "dir-link/s.txt"));
        Assert.Null(SitePaths.ResolveReal(folder, "file-link.txt"));
        Assert.Null(SitePaths.ResolveReal(folder, "dir-link/new.txt"));
    }
}
