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

    [Fact]
    public void A_consistent_site_needs_nothing() 
    {
        var a = Guid.NewGuid(); Put(a, "index.html"); Put(a, "css/a.css");
        var plan = SiteRepair.Make(_root, new Dictionary<Guid, HashSet<string>> { [a] = ["index.html", "css/a.css"] });
        Assert.True(plan.Empty);
    }

    [Fact]
    public void Unbooked_files_and_upload_leftovers_go_and_missing_files_are_dropped_from_the_index()
    {
        var a = Guid.NewGuid();
        Put(a, "index.html");
        var stray = Put(a, "big.bin");
        var temp = Put(a, "css/.upload-abc");
        var plan = SiteRepair.Make(_root, new Dictionary<Guid, HashSet<string>> { [a] = ["index.html", "gone.html"] });
        Assert.Equivalent(new[] { stray, temp }, plan.DeleteFiles);
        Assert.Equal([(a, "gone.html")], plan.DeleteRows);
        Assert.Empty(plan.DeleteFolders);
    }

    [Fact]
    public void The_folder_of_a_site_that_is_gone_is_removed_and_a_site_without_a_folder_loses_its_rows()
    {
        var gone = Guid.NewGuid(); Put(gone, "index.html");
        var nofolder = Guid.NewGuid();
        var plan = SiteRepair.Make(_root, new Dictionary<Guid, HashSet<string>> { [nofolder] = ["index.html"] });
        Assert.Equal([Path.Combine(_root, gone.ToString("N"))], plan.DeleteFolders);
        Assert.Equal([(nofolder, "index.html")], plan.DeleteRows);
    }

    [Fact]
    public void A_link_inside_a_site_folder_is_neither_followed_nor_removed()
    {
        var a = Guid.NewGuid(); Put(a, "index.html");
        var outside = Path.Combine(_root, "outside.txt"); File.WriteAllText(outside, "keep");
        File.CreateSymbolicLink(Path.Combine(_root, a.ToString("N"), "link.txt"), outside);
        var plan = SiteRepair.Make(_root, new Dictionary<Guid, HashSet<string>> { [a] = ["index.html"] });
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
