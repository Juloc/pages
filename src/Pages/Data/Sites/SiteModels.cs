using Base.Core;

namespace Pages.Sites;

/// <summary>What the services of the sites take and give (the shapes of the old JSON API, as they were).</summary>
public sealed record Site(Guid Id, string Name, string State, bool External, bool FallbackIndex, string RouteState, string? RouteNote, long Bytes, int Files, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)
{
    /// <summary>When the newest state of the files was saved; only the list of the sites reads it (null there when the site has no state).</summary>
    public DateTimeOffset? ChangedAt { get; init; }

    /// <summary>Who made the newest state (<c>page</c>, <c>script</c> or <c>ai</c>), or null when that is not known; only the list reads it.</summary>
    public string? ChangedBy { get; init; }

    /// <summary>Whether the site has its own page for unknown addresses (<c>404.html</c> in its top folder); only the read of one site asks it (null elsewhere).</summary>
    public bool? OwnNotFoundPage { get; init; }
}
/// <summary>The list of sites: the cursor of the previous page (null for the first) and how many rows.</summary>
public sealed record SitesQuery(string? After = null, int Limit = 30);
/// <summary>A site with its address (the tool <c>read_site</c>).</summary>
public sealed record SiteDetail(Site Site, RouteInfo Route);
public sealed record SiteRequest(string? Name, string? Language = null);
public sealed record SiteUpdate(Guid Id, bool? External, bool? FallbackIndex = null);
public sealed record RenameRequest(Guid Id, string Name);
/// <summary>What a rename did: the name now and the one before (renaming back to it undoes it), the state and the state of the route.</summary>
public sealed record RenamedSite(Guid Id, string Name, string PreviousName, string State, string RouteState);
/// <summary>The switch "may load from other servers" of one site.</summary>
public sealed record ExternalSwitch(Guid Id, bool External);
public sealed record PreviewLink(string Url);
public sealed record PagesSettings(string? Domain, string? PreviewHost, string? SitesTarget = null);
/// <summary>The settings before and after a change of them.</summary>
public sealed record SettingsChange(PagesSettings Previous, PagesSettings Current);
/// <summary>What the tool <c>read_settings</c> answers: the settings of the sites and whether the proxy app is set up and on (never its key).</summary>
public sealed record SettingsView(string Domain, string PreviewHost, string SitesTarget, bool CaddyConnected);
public sealed record MoveRequest(Guid Id, string? From, string? To);
public sealed record SitePath(Guid Id, string? Path);
public sealed record SiteFileWrite(Guid Id, string? Path, Stream Body, long? Length, bool CreateOnly = false);
/// <summary>One text file to write (the tool <c>write_site_file</c>).</summary>
public sealed record TextFileWrite(Guid Id, string Path, string Text);
/// <summary>What a write of files did: files written, their bytes, and the id of the state it saved (null when the files stayed as they were); <c>undo_site_change</c> takes this id.</summary>
public sealed record FilesWritten(int Written, long Bytes, Guid? Id = null);
/// <summary>What a move or a delete of files did: the id of the state it saved.</summary>
public sealed record FileChange(Guid? Id);
public sealed record SiteText(string Path, string Text);
public sealed record SiteFileOpen(string FullPath, SiteFile File);

/// <summary>
/// The route of a site: its state, its host name (null while no domain is set), the sites port the host has to point to, and whether a preview host is set.
/// SitesTarget: where the route has to point (the setting), or null; then the page names the container port <c>SitesPort</c>.
/// Automatic: the proxy client is configured and on (otherwise the route is made by hand). Want, Reason (a code of the proxy), Since, CheckedAt, CertificateUntil: what the
/// proxy last said. Trouble: <c>key</c>, <c>busy</c> or <c>unreachable</c> while the client has trouble, with BusyUntil and LastGood; PollStopped: nobody is looking actively any more.
/// </summary>
public sealed record RouteInfo(string State, string? Host, int SitesPort, bool PreviewAvailable, string? SitesTarget = null,
    bool Automatic = false, string? Want = null, string? Reason = null, DateTimeOffset? Since = null, DateTimeOffset? CheckedAt = null, DateTimeOffset? CertificateUntil = null,
    string? Trouble = null, DateTimeOffset? BusyUntil = null, DateTimeOffset? LastGood = null, bool PollStopped = false);

/// <summary>The list of sites with whether the proxy app is set up (the route is then made automatically).</summary>
public sealed record SitesView(Page<Site> Page, bool Automatic, bool HasDeleted = false, string? Domain = null);

/// <summary>One of the sites of the widget: its name, state and route, and whether its certificate has been pending for too long.</summary>
public sealed record GlanceSite(Guid Id, string Name, string State, string RouteState, bool CertHanging);

/// <summary>What the widget "Seiten" shows of the person's own sites: how many are online, how many have a problem, whether the proxy app is on, and the three changed last.</summary>
public sealed record SitesGlance(int Online, int Problems, bool Automatic, IReadOnlyList<GlanceSite> Last);

/// <summary>The names of the settings the sites share.</summary>
public static class SiteSettingKeys
{
    /// <summary>The names refused besides the defaults: the setting <c>pages.refusedNames</c>.</summary>
    public const string RefusedNames = "pages.refusedNames";
}

/// <summary>One file of an upload: the path as the browser sent it (checked by <c>UploadPaths.Read</c>), how to open its bytes, its size, and whether it came from the folder drop (then its first segment, the folder's own name, is dropped).</summary>
public sealed record UploadItem(string Path, Func<Stream> Open, long Length, bool Folder);
public sealed record SiteUpload(Guid Id, IReadOnlyList<UploadItem> Items);
/// <summary>What an upload did: how many files were written and how many of them replaced a file; when it stopped early, the path it stopped at and why.</summary>
public sealed record UploadOutcome(int Done, int Replaced, string? StoppedAt, Error? Stopped);

/// <summary>One file of a replace (the tool <c>replace_site_files</c>): the path and exactly one of <c>Text</c> (UTF-8 content) or <c>Base64</c> (binary content).</summary>
public sealed record ReplaceFile(string Path, string? Text = null, string? Base64 = null);
/// <summary>All files of one site replaced at once: the site and the complete new set of files.</summary>
public sealed record ReplaceFiles(Guid Id, IReadOnlyList<ReplaceFile> Files);
/// <summary>What a replace did: files written, old files removed, bytes of the new set, and the id of the state it saved (null when the files stayed as they were); <c>undo_site_change</c> takes this id.</summary>
public sealed record ReplaceOutcome(int Written, int Removed, long Bytes, Guid? Id = null);

/// <summary>One saved state of a site (<c>read_site_versions</c>): when, by which way (<c>page</c>, a tool name, <c>initial</c> for the first state of a site, <c>outside</c> for a change nobody recorded), how many files were added, changed and removed against the state before, and how many files it holds.</summary>
public sealed record SiteState(Guid Id, DateTimeOffset At, string Via, int Added, int Changed, int Removed, int Files);
/// <summary>What one state changed against the one before it (<c>read_site_change</c>): the paths, and for a text file of at most 200 KB that changed, no line difference yet (the base has no text diff).</summary>
public sealed record SiteChange(Guid Id, DateTimeOffset At, string Via, IReadOnlyList<string> Added, IReadOnlyList<string> Changed, IReadOnlyList<string> Removed);
/// <summary>The site and the state to bring back (<c>restore_site_version</c>).</summary>
public sealed record RestoreVersion(Guid Id, Guid StateId);
/// <summary>What a change that brings a site back did: the id of the new state (null when the files were already so) and how many files were added, changed and removed.</summary>
public sealed record BackOutcome(Guid? Id, int Added, int Changed, int Removed);

/// <summary>A deleted site that can still be restored, with the days it is still kept.</summary>
public sealed record DeletedSite(Guid Id, string Name, int DaysLeft);
