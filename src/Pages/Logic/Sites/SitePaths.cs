using System.Text;

namespace Pages.Sites;

/// <summary>
/// The path of a file inside a site: relative, with '/' as separator, no dot-files, no way out of the folder. Every path from outside goes through
/// <see cref="Normalize"/> before it touches a disk or a database. Pure logic, tested.
/// </summary>
public static class SitePaths
{
    public const int MaxPath = 1024, MaxSegment = 255;

    /// <summary>The path as given when it is allowed, else null (the answer is the code <c>path_invalid</c>).</summary>
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrEmpty(raw) || raw.Length > MaxPath * 2) return null;
        // No Unicode normalisation: the app runs with invariant globalization (no ICU), where it does nothing. Names are compared byte for byte,
        // as the file system does; two names that only look alike are two files, which is a nuisance and not a hole.
        var path = raw;
        if (Encoding.UTF8.GetByteCount(path) > MaxPath) return null;
        if (path[0] == '/' || path[^1] == '/') return null;
        foreach (var segment in path.Split('/'))
        {
            if (segment.Length == 0 || segment[0] == '.' || segment == "..") return null;           // empty, ".", "..", every dot-file
            if (segment != segment.Trim() || segment[^1] == '.') return null;                         // spaces at the ends, trailing dot
            if (Encoding.UTF8.GetByteCount(segment) > MaxSegment) return null;
            if (!IsPaired(segment) || segment.Any(c => char.IsControl(c) || c is '\\' or '\uFFFD')) return null;
        }
        return path;
    }

    /// <summary>
    /// Like <see cref="Resolve"/>, and also null when the file or any folder on the way inside the site's folder is a link (the app never makes one; a link
    /// that got there some other way is not followed).
    /// </summary>
    public static string? ResolveReal(string siteFolder, string normalized)
    {
        var full = Resolve(siteFolder, normalized);
        if (full is null) return null;
        var root = Path.GetFullPath(siteFolder);
        for (var p = full; p.Length > root.Length; p = Path.GetDirectoryName(p)!)
        {
            FileSystemInfo info = Directory.Exists(p) ? new DirectoryInfo(p) : new FileInfo(p);
            if (info.Exists && (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint))) return null;
        }
        return full;
    }

    private static bool IsPaired(string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i])) { if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1])) return false; i++; }
            else if (char.IsLowSurrogate(s[i])) return false;
        }
        return true;
    }

    /// <summary>The full path of a file in the folder of a site, or null when it would leave the folder (a second line of defence after <see cref="Normalize"/>).</summary>
    public static string? Resolve(string siteFolder, string normalized)
    {
        var root = Path.GetFullPath(siteFolder);
        var full = Path.GetFullPath(Path.Combine(root, normalized.Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? full : null;
    }
}

/// <summary>The content type of a file, chosen by its extension from a fixed list, never from its content. Unknown is a download.</summary>
public static class ContentTypes
{
    public const string Fallback = "application/octet-stream";

    private static readonly Dictionary<string, string> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8", [".htm"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8", [".js"] = "text/javascript; charset=utf-8", [".mjs"] = "text/javascript; charset=utf-8",
        [".json"] = "application/json", [".webmanifest"] = "application/manifest+json", [".xml"] = "application/xml",
        [".txt"] = "text/plain; charset=utf-8", [".md"] = "text/markdown; charset=utf-8",
        [".svg"] = "image/svg+xml", [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".gif"] = "image/gif",
        [".webp"] = "image/webp", [".avif"] = "image/avif", [".ico"] = "image/x-icon",
        [".woff2"] = "font/woff2", [".pdf"] = "application/pdf",
        [".mp3"] = "audio/mpeg", [".mp4"] = "video/mp4", [".webm"] = "video/webm",
    };

    public static string For(string path) => ByExtension.GetValueOrDefault(Path.GetExtension(path), Fallback);

    /// <summary>Whether the editor may open it: a text type.</summary>
    public static bool IsText(string contentType) => contentType.StartsWith("text/", StringComparison.Ordinal) || contentType is "application/json" or "application/xml" or "application/manifest+json" or "image/svg+xml";
}
