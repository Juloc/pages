using Base.Ui;

namespace Pages.Sites;

/// <summary>The way back from a file action to the same page of the file table (review U-3): the table's <c>after</c> (the path of the last row of the page before) travels through every link and form and comes back to <c>/sites/{id}</c>.</summary>
internal static class SiteBack
{
    /// <summary>The <c>after</c> of the request, only when it is a path a site can hold; else nothing (the first page).</summary>
    public static string After(PageContext c) => SitePaths.Normalize(c.Query("after")) ?? "";

    /// <summary>The query part to add to a link that already has <c>?path=</c>.</summary>
    public static string Extra(string after) => after.Length == 0 ? "" : "&after=" + Uri.EscapeDataString(after);

    /// <summary>The site page, at the page of the table the person came from.</summary>
    public static string To(Guid id, string after) => "/sites/" + id.ToString("D") + (after.Length == 0 ? "" : "?after=" + Uri.EscapeDataString(after));
}
