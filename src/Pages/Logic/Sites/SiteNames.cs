using Base.Core;

namespace Pages.Sites;

/// <summary>The rules for the name of a site, which is the first label of its host name. Pure logic, tested.</summary>
public static class SiteNames
{
    public const int MaxLength = 40;

    /// <summary>
    /// Generic names that are never a site: they have a meaning on any domain (mail, certificates, proxies). The app's own label and the label of the
    /// preview host are added at run time, and the setting <c>pages.refusedNames</c> (empty by default) adds whatever the owner keeps for something else.
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultRefused =
        ["www", "api", "admin", "mail", "ftp", "mta-sts", "autoconfig", "autodiscover", "wpad", "pages"];

    /// <summary>
    /// A name that would pass from what a person typed, to offer when theirs does not (P-13): lower case, umlauts as ae/oe/ue and ß as ss, other accents dropped, every other run of characters one dash, no dash at the start or the end, at most 40.
    /// Empty when nothing usable is left. The result may still be taken or refused; that is said when it is tried.
    /// </summary>
    public static string Suggest(string? raw)
    {
        var s = (raw ?? "").Trim().ToLowerInvariant().Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss");
        // other accents by a fixed list (the decomposition of the runtime is not there in every build of it)
        const string From = "àáâãåāçèéêëìíîïñòóôõøùúûýÿ", To = "aaaaaaceeeeiiiinooooouuuyy";
        var plain = new System.Text.StringBuilder();
        foreach (var ch in s) plain.Append(From.IndexOf(ch) is var i and >= 0 ? To[i] : ch);
        var result = new System.Text.StringBuilder();
        foreach (var ch in plain.ToString())
        {
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9') result.Append(ch);
            else if (result.Length > 0 && result[^1] != '-') result.Append('-');
        }
        var name = result.ToString().TrimEnd('-');
        return name.Length > MaxLength ? name[..MaxLength].TrimEnd('-') : name;
    }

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
