using Base.Ui;

namespace Pages.Sites;

/// <summary>The words and chips of a route: which state a person sees, the chip colour and the text key of a reason (the same set as the 0.x page).</summary>
public static class RouteWords
{
    /// <summary>The state a person sees: a taken-back site whose route is still being removed shows "being removed", whatever the last answer was.</summary>
    public static string Shown(Site site, RouteInfo route) =>
        site.State != "published" && route.Want == "absent" && route.State != "none" ? "removing" : route.State is "asked" or "cert_pending" or "active" or "refused" or "removing" ? route.State : "none";

    public static string ChipKey(string state) => state switch
    {
        "asked" => "sites.route.asked", "cert_pending" => "sites.route.cert_pending", "active" => "sites.route.active", "refused" => "sites.route.refused", "removing" => "sites.route.removing", _ => "sites.route.none",
    };

    public static string LineKey(string state) => state switch
    {
        "asked" => "sites.route.line.asked", "cert_pending" => "sites.route.line.cert_pending", "active" => "sites.route.line.active", "refused" => "sites.route.line.refused", "removing" => "sites.route.line.removing", _ => throw new ArgumentOutOfRangeException(nameof(state), state, "a route without a state has no line"),
    };

    /// <summary>The chip colour of a state: none and removing are quiet, asked and certificate pending wait, active is good, refused is bad.</summary>
    public static string ChipKind(string state) => state switch { "asked" or "cert_pending" => "accent", "active" => "ok", "refused" => "danger", _ => "" };

    /// <summary>Whether the proxy has not finished: the job looks again on its own schedule.</summary>
    public static bool Pending(RouteInfo route) => route.State is "asked" or "cert_pending" or "removing" || route.Want == "absent";

    /// <summary>The text of a reason the proxy gave; a code this app does not know is "the proxy refused the route". The older names for "this name is not free" are the same text.</summary>
    public static string ReasonKey(string? code) => code switch
    {
        "not_in_grant" => "sites.route.reason.not_in_grant",
        "name_not_allowed" => "sites.route.reason.name_not_allowed",
        "name_unavailable" or "host_taken" or "name_taken" or "name_reserved" => "sites.route.reason.name_unavailable",
        "invalid_host" => "sites.route.reason.invalid_host",
        "mode_not_allowed" => "sites.route.reason.mode_not_allowed",
        "limit_reached" => "sites.route.reason.limit_reached",
        "grant_disabled" => "sites.route.reason.grant_disabled",
        "domain_disabled" => "sites.route.reason.domain_disabled",
        "removed_by_owner" => "sites.route.reason.removed_by_owner",
        "apply_failed" => "sites.route.reason.apply_failed",
        "blocked_by_drift" => "sites.route.reason.blocked_by_drift",
        _ => "sites.route.reason.unknown",
    };

    /// <summary>The one badge of the site list: draft; online; online with the route still coming (asked, certificate pending); online with the route missing (none, refused, removing). Without the proxy app (not automatic) a published site is just online.</summary>
    public static (string Key, string Kind) ListState(Site s, bool automatic) => ListState(s.State, s.RouteState, automatic);

    public static (string Key, string Kind) ListState(string state, string routeState, bool automatic)
    {
        if (state != "published") return ("sites.draft", "accent");
        if (!automatic || routeState == "active") return ("sites.online", "ok");
        return routeState is "asked" or "cert_pending" ? ("sites.online_coming", "accent") : ("sites.online_missing", "danger");
    }

    /// <summary>The text key of the state line of the site page, from the same state as the badge of the list (<see cref="ListState"/>): a draft; a site published without a domain (no address to show); the address a published site answers under.</summary>
    public static string StateLineKey(Site s, bool automatic, string? host) =>
        ListState(s, automatic).Key == "sites.draft" ? "sites.draft_line" : host is null ? "sites.online_no_host" : "sites.online_at";

    /// <summary>Whether the route details show on the site page: only with the proxy app set up, a published site and a route that is not active.</summary>
    public static bool ShowsDetails(Site site, RouteInfo route, string state) => route.Automatic && ((site.State == "published" && state != "active") || Pending(route));   // a draft whose route is still being removed keeps "Check now"
}
