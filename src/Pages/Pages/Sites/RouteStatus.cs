using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// What a site page says about the route at the proxy: the state in one line, and, when the route is not active, the chip, the line that tells what happens, the reason a refusal gave, the proxy's trouble, and (only with the right to write) the buttons "Ask again" and "Check now".
/// It is the inside of the page's <see cref="LiveRegion"/> and the answer of <see cref="SiteRoutePart"/> (the same markup, so the region replaces what changed and nothing else). Without script the page shows the state of its load.
/// </summary>
public sealed class RouteStatus(Site site, RouteInfo route, bool canWrite) : IComponent
{
    public void Write(ref Html h)
    {
        var state = RouteWords.Shown(site, route);
        var published = site.State == "published";
        var host = route.Host;
        h.Open(Tag.Div); h.Class("stack"u8);
        StateLine(ref h, published, host);
        if (RouteWords.ShowsDetails(site, route, state)) Details(ref h, state, host);
        else if (published && host is not null && !route.Automatic) new FoldCard("sites.by_hand_summary", ByHand(route, host)).Write(ref h);
        h.Close(Tag.Div);
    }

    /// <summary>The state in one line: a draft only the person sees, or the address a published site answers under (it opens in a new tab, P-03). The words come from <see cref="RouteWords.StateLineKey"/>, the one place that also decides the badge of the list. Without a domain there is no address: the way to the settings follows (P-01).</summary>
    private void StateLine(ref Html h, bool published, string? host)
    {
        h.Open(Tag.P); h.Class("state-line"u8);
        // the words say the state; no chip in front, it would say it twice (review U-1)
        var key = RouteWords.StateLineKey(site, route.Automatic, host);
        h.T(key);
        if (key == "sites.online_at")
        {
            h.Text(" ");
            h.Open(Tag.A); h.Set(Attr.Href, SiteAddress.Url(host!)); h.Set(Attr.Target, "_blank"); h.Set(Attr.Rel, "noopener noreferrer"); h.Open(Tag.Code); h.Text(host!); h.Close(Tag.Code); h.Close(Tag.A);
        }
        h.Close(Tag.P);
        if (host is null)
        {
            // a published site says in its own sentence that the domain is missing; only a draft needs the reason why it cannot be published
            h.Open(Tag.P); h.Class("muted"u8);
            if (!published) { h.T("sites.no_domain"); h.Text(" "); }
            h.Open(Tag.A); h.Set(Attr.Href, "/settings"); h.T("sites.no_domain_link"); h.Close(Tag.A);
            h.Close(Tag.P);
        }
    }

    /// <summary>Only with the proxy app set up, a published site and a route that is not active: the chip, what happens, the reason, the proxy's trouble and the buttons.</summary>
    private void Details(ref Html h, string state, string? host)
    {
        var id = site.Id.ToString("D");
        var action = "/sites/" + id + "/address";
        h.Open(Tag.Div); h.Class("cluster"u8);
        h.Open(Tag.Span); h.Class("muted"u8); h.T("sites.route.title"); h.Close(Tag.Span);
        Badge.Write(ref h, RouteWords.ChipKey(state), RouteWords.ChipKind(state));
        h.Close(Tag.Div);

        if (host is not null && state == "none") { h.Open(Tag.P); h.Class("muted"u8); h.T("sites.route.ask_first_text"); h.Close(Tag.P); }
        else if (state != "none")
        {
            h.Open(Tag.P); h.Class("muted"u8); h.T(RouteWords.LineKey(state)); h.Close(Tag.P);
            if (state == "refused" || (state == "asked" && route.Reason is { Length: > 0 })) new Notice(state == "refused" ? "danger" : "info", new T(RouteWords.ReasonKey(route.Reason))).Write(ref h);
        }
        if (route.Trouble is { } trouble) Trouble(ref h, trouble);
        if (route.PollStopped && RouteWords.Pending(route)) { h.Open(Tag.P); h.Class("muted"u8); h.T("sites.route.trouble.stopped"); h.Close(Tag.P); }

        var ask = state == "refused";
        var askFirst = host is not null && state == "none";
        var check = RouteWords.Pending(route);
        // the buttons post to services that need the right to write (review U-10)
        if (canWrite && (ask || askFirst || check))
        {
            h.Open(Tag.Div); h.Class("cluster"u8);
            if (ask) new PostButton(action, "sites.route.ask") { Kind = ButtonKind.Outline, Mini = false, IconName = Ic.Refresh, Name = "do", Value = "ask" }.Write(ref h);
            if (askFirst) new PostButton(action, "sites.route.ask_first") { Kind = ButtonKind.Outline, Mini = false, Name = "do", Value = "ask" }.Write(ref h);
            if (check) new PostButton(action, "sites.route.check") { Kind = ButtonKind.Quiet, Mini = false, IconName = Ic.Refresh, Name = "do", Value = "check" }.Write(ref h);
            h.Close(Tag.Div);
        }
    }

    /// <summary>Until the proxy app makes the route: the line to add by hand (host name, and where it has to point), in the base's fold card so it stays closed until opened, as the base's <see cref="Notice"/>.</summary>
    private static IComponent ByHand(RouteInfo route, string host)
    {
        var line = route.SitesTarget is { } target
            ? new Say("sites.by_hand_target", ("host", host), ("target", target))
            : new Say("sites.by_hand_route", ("host", host), ("port", route.SitesPort.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var parts = new List<IComponent> { new El(Tag.P, new T("sites.by_hand")), new El(Tag.P, new El(Tag.Code, line)) };
        if (route.SitesTarget is null) parts.Add(new El(Tag.P, new T("sites.by_hand_port_hint")));
        return new Notice("info", [.. parts]);
    }

    private void Trouble(ref Html h, string trouble)
    {
        IComponent line = trouble switch
        {
            "busy" => route.BusyUntil is { } until ? new SayAt("sites.route.trouble.busy", "time", until) : new T("sites.route.trouble.busy_soon"),
            "key" => new T("sites.route.trouble.key"),
            "unreachable" => route.LastGood is { } good ? new SayAt("sites.route.trouble.unreachable", "time", good) : new T("sites.route.trouble.unreachable_never"),
            _ => new T("sites.route.trouble.unreachable_never"),
        };
        new Notice(trouble == "key" ? "danger" : "warn", line).Write(ref h);
    }
}
