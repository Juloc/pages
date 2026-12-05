namespace Pages.Sites;

/// <summary>The limits of a site (SCOPE: 200 MB and 2000 files per site, a single file at most 50 MB).</summary>
public static class SiteLimits
{
    public const long MaxFile = 50L * 1024 * 1024, MaxSite = 200L * 1024 * 1024;
    public const int MaxFiles = 2000;

    /// <summary>Whether a file of <paramref name="size"/> bytes fits, when the site holds <paramref name="siteBytes"/> in <paramref name="siteFiles"/> files and the path
    /// is already there with <paramref name="replacedBytes"/> bytes (null for a new path). Returns an error code or null.</summary>
    public static string? Check(long size, long siteBytes, int siteFiles, long? replacedBytes)
    {
        if (size > MaxFile) return "file_too_large";
        if (siteBytes - (replacedBytes ?? 0) + size > MaxSite) return "site_too_large";
        if (replacedBytes is null && siteFiles + 1 > MaxFiles) return "too_many_files";
        return null;
    }
}
