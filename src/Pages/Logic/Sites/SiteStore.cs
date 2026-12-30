using Base.Core;
using Base.Data;
using Npgsql;
using Pages.Proxy;

namespace Pages.Sites;


/// <summary>The sites of a person. Every statement names the owner (DATA-03).</summary>
public sealed class SiteStore(NpgsqlDataSource db, SiteFolders folders, Pages.Serving.SiteDirectory directory, SiteFileStore files, SiteVersionStore versions, ProxySettingsStore proxy, RouteStore routes, RouteSignal signal)
{
    private const string Columns = "id, name, state, external, fallback_index, route_state, route_note, bytes, files, created_at, updated_at";

    public static Site Read(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetBoolean(3), r.GetBoolean(4), r.GetString(5), r.TextOrNull(6), r.GetInt64(7), r.GetInt32(8), r.Time(9), r.Time(10));

    /// <summary>One page of the list by name (keyset: the names after the cursor). $2 is null for the first page.
    /// The one statement also brings the newest state of each site (when and who) and the instance setting of the domain ($4 is its key), so a list asks nothing per site.
    /// </summary>
    public const string PageSql =
        $"select {Columns}, v.changed_at, v.changed_by, (select value #>> '{{}}' from instance_settings where key = $4) from sites " +
        "left join lateral (select created_at as changed_at, coalesce(actor, case when via = 'page' then 'page' end) as changed_by from site_versions where site_id = sites.id order by seq desc limit 1) v on true " +
        "where user_id = $1 and deleted_at is null and ($2::text is null or name > $2) order by name limit $3";

    /// <summary>A row of <see cref="PageSql"/>.</summary>
    public static (Site Site, string? Domain) ReadListed(NpgsqlDataReader r) => (Read(r) with { ChangedAt = r.IsDBNull(11) ? null : r.Time(11), ChangedBy = r.TextOrNull(12) }, r.TextOrNull(13));
    public const string FindSql =
        $"select {Columns}, exists (select 1 from site_files where site_id = sites.id and path = '{Pages.Serving.SiteServer.OwnNotFoundFile}') from sites where user_id = $1 and id = $2 and deleted_at is null";

    /// <summary>A row of <see cref="FindSql"/>.</summary>
    public static Site ReadFound(NpgsqlDataReader r) => Read(r) with { OwnNotFoundPage = r.GetBoolean(11) };

    /// <summary>Whether the person has a site in the bin that can still be restored ($2: the oldest moment it may have been deleted).</summary>
    public const string HasDeletedSql = "select exists (select 1 from sites where user_id = $1 and deleted_at > $2)";

    /// <summary>The sites of the person in the bin that can still be restored, the one deleted last first ($2 as above). At most 100: the page draws them all.</summary>
    public const string DeletedSql = "select id, name, deleted_at from sites where user_id = $1 and deleted_at > $2 order by deleted_at desc limit 100";

    public Task<Site?> FindAsync(Guid userId, Guid id, CancellationToken ct = default) =>
        db.FirstAsync(FindSql, ReadFound, ct, userId, id);

    /// <summary>Makes the site and its folder with the start template. A taken name is a conflict.</summary>
    public async Task<Result<Site>> CreateAsync(Guid userId, string name, CancellationToken ct = default, string? language = null)
    {
        var id = Ids.New();
        var (bytes, sha) = folders.CreateFromTemplate(id, language);
        try
        {
            var made = await db.InTransactionAsync<Result<Site>>(async (conn, tx) =>
            {
                await using var cmd = conn.Cmd(tx, $"insert into sites (id, user_id, name, bytes, files) values ($1, $2, $3, $4, 1) returning {Columns}", id, userId, name, bytes);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                await r.ReadAsync(ct);
                var site = Read(r);
                await r.CloseAsync();
                await conn.ExecAsync(tx, "insert into site_files (site_id, path, bytes, type, sha256) values ($1, $2, $3, $4, $5)", ct,
                    id, SiteFolders.TemplateFile, bytes, ContentTypes.For(SiteFolders.TemplateFile), sha);
                return site;
            }, ct);
            directory.Invalidate();   // the app port's memory of hosts must learn the new site's host at once (gate review G-3)
            return made;
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            folders.Delete(id);
            return Error.Conflict("name_taken", "That name is taken.");
        }
        catch { folders.Delete(id); throw; }
    }

    /// <summary>Changes the name and/or the switch. A rename of a site that has a route at the proxy queues the old host for removal and, when the site is published, asks for the new one.</summary>
    public async Task<Result<Site>> UpdateAsync(Guid userId, Guid id, string? name, bool? external, bool? fallbackIndex, CancellationToken ct = default)
    {
        var cfg = await proxy.GetAsync(ct);
        var domain = await routes.DomainAsync(ct);
        try
        {
            var site = await db.InTransactionAsync<Site?>(async (conn, tx) =>
            {
                string? oldName = null, state = null, routeState = null, want = null;
                await using (var cmd = conn.Cmd(tx, "select name, state, route_state, route_want from sites where user_id = $1 and id = $2 and deleted_at is null for update", userId, id))
                await using (var r = await cmd.ExecuteReaderAsync(ct))
                    if (await r.ReadAsync(ct)) (oldName, state, routeState, want) = (r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3));
                if (oldName is null) return null;
                var renamed = name is not null && name != oldName;
                var hadRoute = routeState != "none" || want != "none";
                var newHost = renamed ? RouteHosts.Of(name!, domain) : null;
                if (renamed && hadRoute && RouteHosts.Of(oldName, domain) is { } oldHost)
                    await conn.ExecAsync(tx, "insert into route_removals (host) values ($1) on conflict (host) do nothing", ct, oldHost);
                var askNew = renamed && state == "published" && newHost is not null && (hadRoute || cfg.Active);
                if (askNew) await conn.ExecAsync(tx, "delete from route_removals where host = $1", ct, newHost!);
                await using var up = conn.Cmd(tx,
                    $"update sites set name = coalesce($3, name), external = coalesce($4, external), fallback_index = coalesce($7, fallback_index), updated_at = now(), " +
                    "route_want = case when not $5 then route_want when $6 then 'present' else 'none' end, " +
                    "route_state = case when not $5 then route_state when $6 then 'asked' else 'none' end, " +
                    "route_since = case when $5 then null else route_since end, route_note = case when $5 then null else route_note end, " +
                    "route_checked_at = case when $5 then null else route_checked_at end, route_cert_until = case when $5 then null else route_cert_until end " +
                    $"where user_id = $1 and id = $2 and deleted_at is null returning {Columns}", userId, id, name, external, renamed, askNew, fallbackIndex);
                await using var rd = await up.ExecuteReaderAsync(ct);
                await rd.ReadAsync(ct);
                return Read(rd);
            }, ct);
            directory.Invalidate();
            signal.Wake();
            return site is null ? Error.NotFound() : site;
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Error.Conflict("name_taken", "That name is taken.");
        }
    }

    /// <summary>
    /// Publishes or takes back a site. Taking back is a draft at once, whatever the proxy does; the route is asked to go (<c>route_want = absent</c>) and the job removes it.
    /// Publishing asks for the route when the client is switched on (or the site had a route before); otherwise the route state stays "none" and the route is added by hand.
    /// </summary>
    public async Task<Site?> SetStateAsync(Guid userId, Guid id, bool published, CancellationToken ct = default)
    {
        var cfg = await proxy.GetAsync(ct);
        var domain = await routes.DomainAsync(ct);
        var current = await FindAsync(userId, id, ct);
        if (current is null) return null;
        var host = RouteHosts.Of(current.Name, domain);
        var ask = published && host is not null && (cfg.Active || current.RouteState != "none");
        var site = await db.InTransactionAsync<Site?>(async (conn, tx) =>
        {
            if (ask) await conn.ExecAsync(tx, "delete from route_removals where host = $1", ct, host!);
            await using var cmd = conn.Cmd(tx,
                "update sites set state = $3, updated_at = now(), " +
                "route_want = case when $4 and state = 'draft' then 'present' when not $5 and state = 'published' then (case when route_state = 'none' then 'none' else 'absent' end) else route_want end, " +
                "route_state = case when $4 and state = 'draft' then 'asked' else route_state end, " +
                "route_since = case when $4 and state = 'draft' then null else route_since end, route_note = case when $4 and state = 'draft' then null else route_note end, " +
                "route_checked_at = case when $4 and state = 'draft' then null else route_checked_at end, route_cert_until = case when $4 and state = 'draft' then null else route_cert_until end " +
                $"where user_id = $1 and id = $2 and deleted_at is null returning {Columns}", userId, id, published ? "published" : "draft", ask, published);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            return await r.ReadAsync(ct) ? Read(r) : null;
        }, ct);
        directory.Invalidate();
        signal.Wake();
        return site;
    }

    /// <summary>The ids of every site of a person; the statement names the owner (DATA-03).</summary>
    public Task<List<Guid>> IdsOfAsync(Guid userId, CancellationToken ct = default) =>
        db.QueryAsync("select id from sites where user_id = $1", r => r.GetGuid(0), ct, userId);

    // one clearing at a time: the call after a delete and the hourly worker may meet
    private readonly SemaphoreSlim _clearing = new(1, 1);

    /// <summary>
    /// Clears what the sites of deleted persons left behind (table <c>site_leftovers</c>, written by the database in the transaction of the delete): the route at the proxy is queued for removal, unless a site of that name wants it by now,
    /// the folder and the kept contents go. Returns how many sites. It can run again after a fault.
    /// </summary>
    public async Task<int> ClearLeftoversAsync(CancellationToken ct = default)
    {
        await _clearing.WaitAsync(ct);
        try
        {
            var left = await db.QueryAsync("select site_id, name, routed, contents from site_leftovers", r => (Id: r.GetGuid(0), Name: r.GetString(1), Routed: r.GetBoolean(2), Contents: r.GetFieldValue<byte[][]>(3)), ct);
            if (left.Count == 0) return 0;
            var domain = await routes.DomainAsync(ct);
            foreach (var site in left)
            {
                if (site.Routed && RouteHosts.Of(site.Name, domain) is { } host)
                    await db.ExecAsync("insert into route_removals (host) select $1 where not exists (select 1 from sites where name = $2 and deleted_at is null and route_want = 'present') on conflict (host) do nothing", ct, host, site.Name);
                folders.Delete(site.Id);
                await versions.CollectAsync(site.Contents, ct);
                await db.ExecAsync("delete from site_leftovers where site_id = $1", ct, site.Id);
            }
            directory.Invalidate();
            signal.Wake();
            return left.Count;
        }
        finally { _clearing.Release(); }
    }

    /// <summary>
    /// Puts a site of the person in the bin, in the caller's transaction: a draft without route or preview from now on, found by no list, page, tool or public address (every read says <c>deleted_at is null</c>); its files and states stay.
    /// A route it had at the proxy is queued for removal. Returns its name, or null when the person has no such site (a site in the bin included). The caller's service is followed by <see cref="Changed"/> after the commit.
    /// </summary>
    public async Task<string?> ArchiveAsync(SqlTx tx, Guid userId, Guid id, DateTimeOffset now, CancellationToken ct = default)
    {
        var domain = await routes.DomainAsync(ct);
        var found = await tx.QueryAsync("select name, route_state <> 'none' or route_want <> 'none' from sites where user_id = $1 and id = $2 and deleted_at is null for update", r => (Name: r.GetString(0), HadRoute: r.GetBoolean(1)), ct, userId, id);
        if (found.Count == 0) return null;
        var (name, hadRoute) = found[0];
        if (hadRoute && RouteHosts.Of(name, domain) is { } host)
            await tx.ExecAsync("insert into route_removals (host) values ($1) on conflict (host) do nothing", ct, host);
        await tx.ExecAsync("delete from previews where site_id = $1", ct, id);
        await tx.ExecAsync("update sites set deleted_at = $3, state = 'draft', route_want = 'none', route_state = 'none', route_since = null, route_note = null, route_checked_at = null, route_cert_until = null where user_id = $1 and id = $2", ct, userId, id, now);
        return name;
    }

    /// <summary>Takes a site of the person out of the bin, as a draft, when it went in less than <see cref="Bin.Keep"/> ago. False: no such site of theirs in the bin, or it is too old. A name that is taken meanwhile throws a unique violation.</summary>
    public async Task<bool> UnarchiveAsync(SqlTx tx, Guid userId, Guid id, DateTimeOffset now, CancellationToken ct = default) =>
        await Bin.RestoreAsync(tx, "sites", id, userId, now, ct);

    /// <summary>What the served sites and the proxy job must hear after a site went into or out of the bin.</summary>
    public void Changed()
    {
        directory.Invalidate();
        signal.Wake();
    }

    /// <summary>Deletes for good the sites that have been in the bin for <see cref="Bin.Keep"/> or longer, with their folders, states and contents. Returns how many.</summary>
    public async Task<int> PurgeBinAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var before = now - Bin.Keep;
        var due = await db.QueryAsync("select user_id, id from sites where deleted_at <= $1", r => (User: r.GetGuid(0), Id: r.GetGuid(1)), ct, before);
        var gone = 0;
        foreach (var (user, id) in due)
            if (await DeleteAsync(user, id, ct, before)) gone++;
        return gone;
    }

    /// <summary>
    /// Deletes the site, its folder and its states for good, at a time when no change of its files is running (the end of the bin). A route the site had at the proxy is queued for removal.
    /// With <paramref name="archivedBefore"/> only a site that went into the bin until then (one restored meanwhile stays).
    /// </summary>
    public Task<bool> DeleteAsync(Guid userId, Guid id, CancellationToken ct = default, DateTimeOffset? archivedBefore = null) =>
        files.ExclusiveAsync(id, async () =>
        {
            var domain = await routes.DomainAsync(ct);
            var kept = await versions.ContentsOfSiteAsync(id, ct);   // the states go with the row; their contents go below when no other state uses them
            var deleted = await db.InTransactionAsync(async (conn, tx) =>
            {
                string? name = null; var hadRoute = false;
                await using (var cmd = conn.Cmd(tx, "select name, route_state <> 'none' or route_want <> 'none' from sites where user_id = $1 and id = $2 and ($3::timestamptz is null or deleted_at <= $3) for update", userId, id, archivedBefore))
                await using (var r = await cmd.ExecuteReaderAsync(ct))
                    if (await r.ReadAsync(ct)) (name, hadRoute) = (r.GetString(0), r.GetBoolean(1));
                if (name is null) return false;
                if (hadRoute && RouteHosts.Of(name, domain) is { } host)
                    await conn.ExecAsync(tx, "insert into route_removals (host) values ($1) on conflict (host) do nothing", ct, host);
                return await conn.ExecAsync(tx, "delete from sites where user_id = $1 and id = $2", ct, userId, id) == 1;
            }, ct);
            if (!deleted) return false;
            folders.Delete(id);
            await versions.CollectAsync(kept, ct);
            directory.Invalidate();
            signal.Wake();
            return true;
        }, ct);
}
