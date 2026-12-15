using Pages.Sites;

namespace Pages.Tests;

public class SitePathTests
{
    [Theory]
    [InlineData("index.html")]
    [InlineData("css/site.css")]
    [InlineData("a/b/c/d.txt")]
    [InlineData("Bild 1.png")]
    [InlineData("größe.txt")]
    [InlineData("a..b")]
    [InlineData("a-b_c.js")]
    public void Good_paths_pass(string path) => Assert.Equal(path, SitePaths.Normalize(path));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/index.html")]
    [InlineData("a/")]
    [InlineData("a//b")]
    [InlineData("./a")]
    [InlineData("a/./b")]
    [InlineData("../a")]
    [InlineData("a/../b")]
    [InlineData("a/..")]
    [InlineData("..")]
    [InlineData(".htaccess")]
    [InlineData("a/.git/config")]
    [InlineData(".upload-1234")]
    [InlineData("a\\b")]
    [InlineData("..\\a")]
    [InlineData("a\0b")]
    [InlineData("a\nb")]
    [InlineData("a\tb")]
    [InlineData(" a")]
    [InlineData("a ")]
    [InlineData("a/ b")]
    [InlineData("a.")]
    [InlineData("a/b.")]
    [InlineData("C:\\windows")]
    public void Dangerous_paths_are_refused(string? path) => Assert.Null(SitePaths.Normalize(path));

    [Fact]
    public void A_lone_surrogate_is_refused() => Assert.Null(SitePaths.Normalize("a\uD800b.txt"));

    [Fact]
    public void Lengths_are_limited_in_bytes()
    {
        Assert.NotNull(SitePaths.Normalize(new string('a', 255)));
        Assert.Null(SitePaths.Normalize(new string('a', 256)));
        Assert.Null(SitePaths.Normalize(new string('ä', 128)));         // 256 bytes
        Assert.Null(SitePaths.Normalize(string.Join("/", Enumerable.Repeat(new string('a', 200), 6))));   // over 1024
    }

    [Theory]
    [InlineData("index.html")]
    [InlineData("a/b/c.txt")]
    public void A_resolved_path_stays_in_the_folder(string path)
    {
        var folder = Path.Combine(Path.GetTempPath(), "pages-test", "site");
        var full = SitePaths.Resolve(folder, path);
        Assert.NotNull(full);
        Assert.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, full);
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("a/../../x")]
    [InlineData("..")]
    [InlineData("")]
    public void Resolve_refuses_a_way_out_even_without_normalising(string path) =>
        Assert.Null(SitePaths.Resolve(Path.Combine(Path.GetTempPath(), "pages-test", "site"), path));

    [Theory]
    [InlineData("a.html", "text/html; charset=utf-8")]
    [InlineData("A.HTML", "text/html; charset=utf-8")]
    [InlineData("x/y.css", "text/css; charset=utf-8")]
    [InlineData("a.svg", "image/svg+xml")]
    [InlineData("a.exe", "application/octet-stream")]
    [InlineData("noextension", "application/octet-stream")]
    [InlineData("a.html.exe", "application/octet-stream")]
    [InlineData("a.php", "application/octet-stream")]
    public void The_type_comes_from_the_extension_list(string path, string type) => Assert.Equal(type, ContentTypes.For(path));

    [Theory]
    [InlineData(1, 0L, 0, null, null)]
    [InlineData(50_000_000L, 0L, 0, null, null)]
    [InlineData(50_000_001L, 0L, 0, null, "file_too_large")]
    [InlineData(1000L, 200_000_000L, 5, null, "site_too_large")]
    [InlineData(1000L, 200_000_000L, 5, 1000L, null)]               // replacing: the old size does not count twice
    [InlineData(10L, 100L, 2000, null, "too_many_files")]
    [InlineData(10L, 100L, 2000, 10L, null)]                      // replacing does not add a file
    public void Limits(long size, long siteBytes, int siteFiles, long? replaced, string? expected) =>
        Assert.Equal(expected, SiteLimits.Check(size, siteBytes, siteFiles, replaced));
}
