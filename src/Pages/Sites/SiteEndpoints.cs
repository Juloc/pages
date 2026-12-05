using Base.Core;
using Base.Web;
using Base.Web.Settings;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

public sealed record SiteRequest(string? Name, bool? External, bool? FallbackIndex = null);
public sealed record PreviewLink(string Url);
public sealed record PagesSettings(string? Domain, string? PreviewHost, string? SitesTarget = null);
public sealed record MoveRequest(string? From, string? To);
/// <summary>
/// The route of a site: its state, its host name (null while no domain is set), the sites port the host has to point to, and whether a preview host is set.
/// SitesTarget: where the route has to point (the setting), or null; then the page names the container port <c>SitesPort</c>.
/// Automatic: the proxy client is configured and on (otherwise the route is made by hand). Want, Reason (a code of the proxy), Since, CheckedAt, CertificateUntil: what the
/// proxy last said. Trouble: <c>key</c>, <c>busy</c> or <c>unreachable</c> while the client has trouble, with BusyUntil and LastGood; PollStopped: nobody is looking actively any more.
/// </summary>
public sealed record RouteInfo(string State, string? Host, int SitesPort, bool PreviewAvailable, string? SitesTarget = null,
    bool Automatic = false, string? Want = null, string? Reason = null, DateTimeOffset? Since = null, DateTimeOffset? CheckedAt = null, DateTimeOffset? CertificateUntil = null,
    string? Trouble = null, DateTimeOffset? BusyUntil = null, DateTimeOffset? LastGood = null, bool PollStopped = false);

/// <summary>The sites: the records of the old JSON API and the setting key of the refused names. Only the administrator makes and changes sites (SEC-03).</summary>
internal static class SiteEndpoints
{
    /// <summary>The names refused besides the defaults: the setting <c>pages.refusedNames</c>.</summary>
    public const string RefusedSetting = "pages.refusedNames";

    // P0 (move to base 1.x): the 0.x endpoints of the sites (MapSites, RouteOf, CheckName) are gone from here; P1 makes them services (see git history of dev).
}
