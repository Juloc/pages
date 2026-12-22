using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// One site of the start page as a tile: the state, the name, the address, the space and the files, and when and by whom it was changed last. The whole tile leads to the site in Pages (the name's link is stretched over it);
/// the address of a published site lies above it and opens the website itself in a new tab. A draft shows its later address without a link.
/// </summary>
internal sealed class SiteTile(Site site, bool automatic, string? domain) : IComponent
{
    public void Write(ref Html h)
    {
        var published = site.State == "published";
        var host = domain is null ? null : site.Name + "." + domain;
        // media-link and dd are the base's: a link stretched over its positioned box, and a positioned box (it lies above that link, being later in the tile)
        h.Open(Tag.Section); h.Class("card"u8); h.Class("pad"u8); h.Class("stack"u8); h.Class("dd"u8);
        h.Open(Tag.Div); h.Class("cluster"u8); h.Class("between"u8);
        new Lead(Ic.Globe, "c").Write(ref h);
        StateBadge(site.State, site.RouteState, automatic).Write(ref h);
        h.Close(Tag.Div);

        h.Open(Tag.H2); h.Class("tile-title"u8);
        h.Open(Tag.A); h.Class("media-link"u8); h.SetUrl(Attr.Href, "/sites/", site.Id); h.Text(site.Name); h.Close(Tag.A);
        h.Close(Tag.H2);

        if (host is not null)
        {
            h.Open(Tag.Div);
            if (published)
            {
                h.Class("dd"u8);
                h.Open(Tag.A); h.Class("rn"u8); h.Class("mono"u8); h.Set(Attr.Href, SiteAddress.Url(host)); h.Set(Attr.Target, "_blank"); h.Set(Attr.Rel, "noopener"); h.Text(host); h.Close(Tag.A);
            }
            else
            {
                h.Open(Tag.Span); h.Class("rn"u8); h.Class("mono"u8); h.Class("muted"u8); h.Text(host); h.Close(Tag.Span);
            }
            h.Close(Tag.Div);
        }
        else if (published)
        {
            h.Open(Tag.Span); h.Class("muted"u8); h.T("sites.online_no_host"); h.Close(Tag.Span);
        }

        Space(ref h).Write(ref h);

        h.Open(Tag.Span); h.Class("rm"u8);
        h.T("sites.tile.changed"); h.Text(" "); h.Ago(site.ChangedAt ?? site.UpdatedAt);
        if (site.ChangedBy is { } by)
        {
            h.Text(" · ");
            h.T(by switch { SiteActor.Script => "sites.by.script", SiteActor.Ai => "sites.by.ai", _ => "states.via.page" });
        }
        h.Close(Tag.Span);
        h.Close(Tag.Section);
    }

    /// <summary>The badge of <see cref="RouteWords.ListState(string, string, bool)"/>, with the icons of the list's states: a globe for online, a pen for a draft, a clock while the route comes. Also the widget's.</summary>
    internal static Badge StateBadge(string state, string routeState, bool automatic)
    {
        var (key, kind) = RouteWords.ListState(state, routeState, automatic);
        return key switch
        {
            "sites.draft" => new Badge(key, BadgeKind.Info) { IconName = Ic.Edit },
            "sites.online" => new Badge(key, kind) { IconName = Ic.Globe },
            "sites.online_coming" => new Badge(key, BadgeKind.Gone) { IconName = Ic.Clock },
            _ => new Badge(key, kind),
        };
    }

    private Meter Space(ref Html h)
    {
        Span<char> size = stackalloc char[Format.BufferSize];
        var used = new string(size[..Format.Bytes(size, site.Bytes, h.Texts.Format)]);
        var files = h.Plain(site.Files == 1 ? "sites.files_count.one" : "sites.files_count.other").Replace("{n}", site.Files.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        return new Meter((double)site.Bytes, SiteLimits.MaxSite) { LabelKey = "sites.tile.space", Text = used + " · " + files };
    }
}
