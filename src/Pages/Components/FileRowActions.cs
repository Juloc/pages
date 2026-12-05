using Base.Ui;

namespace Pages;

/// <summary>
/// STOPGAP (CODE-07): the quiet icon buttons of a row whose address carries the row's key in the QUERY (<c>/sites/{id}/edit?path=css/site.css</c>). <c>RowAction.Link</c> of the base builds an address from a fixed start, the id of the row and a
/// fixed end, and takes a row key of at most 60 letters, digits and dashes, which a path is not. It belongs in the base (a <c>RowAction.Link</c> with a query value). The look is the base's own (<c>btn sm quiet icon-only</c>); like all quiet row
/// buttons they are hidden on a phone, where the row itself leads to the file's page that holds the same actions.
/// </summary>
public static class FileRowActions
{
    /// <summary>One icon link to <paramref name="href"/> (a path of this server, checked by the writer); <paramref name="danger"/> tints it.</summary>
    public static void Link(ref Html h, string href, string labelKey, string icon, bool danger = false)
    {
        h.Open(Tag.A); h.Class("btn"u8); h.Class("sm"u8); h.Class("quiet"u8); h.Class("icon-only"u8); if (danger) h.Class("danger-ink"u8);
        h.Set(Attr.Href, href); h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey);
        Icon.Write(ref h, icon);
        h.Close(Tag.A);
    }
}
