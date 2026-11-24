using Base.Core;

namespace Pages.Sites;

/// <summary>The rules for the name of a site, which is the first label of its host name. Pure logic, tested.</summary>
public static class SiteNames
{
    public const int MaxLength = 40;

    /// <summary>Names the app keeps for itself and for the apps of the family. The setting <c>pages.refusedNames</c> adds to it.</summary>
    public static readonly IReadOnlyList<string> DefaultRefused =
    [
        "www", "pages", "app", "api", "admin", "base", "hub", "os", "julos", "caddy", "arr", "watch", "read", "ani", "cook",
        "finance", "receipts", "notes", "calendar", "todo", "paper", "photos", "drive", "health", "life", "mail", "ftp",
    ];

    /// <summary>Lower case letters, digits and dash; 1 to 40; no dash at the start or the end. Returns the normalised name or null with a code.</summary>
    public static string? Check(string? raw, IEnumerable<string> refused, out string? code)
    {
        code = null;
        var name = (raw ?? "").Trim().ToLowerInvariant();
        if (name.Length == 0) { code = Validator.Required; return null; }
        if (name.Length > MaxLength) { code = Validator.TooLong; return null; }
        if (name[0] == '-' || name[^1] == '-' || !name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')) { code = Validator.NotValid; return null; }
        if (refused.Contains(name, StringComparer.Ordinal)) { code = "name_refused"; return null; }
        return name;
    }
}
