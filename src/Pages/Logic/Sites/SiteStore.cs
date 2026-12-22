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

    /// <summary>One page of the list by name (keyset: the names after the cursor). $2 is null for the first page.</summary>
    public const string PageSql = $"select {Columns} from sites where user_id = $1 and ($2::text is null or name > $2) order by name limit $3";
    public const string FindSql = $"select {Columns} from sites where user_id = $1 and id = $2";

    public Task<Site?> FindAsync(Guid userId, Guid id, CancellationToken ct = default) =>
        db.FirstAsync(FindSql, Read, ct, userId, id);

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
                await using (var cmd = conn.Cmd(tx, "select name, state, route_state, route_want from sites where user_id = $1 and id = $2 for update", userId, id))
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
                    $"where user_id = $1 and id = $2 returning {Columns}", userId, id, name, external, renamed, askNew, fallbackIndex);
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
                $"where user_id = $1 and id = $2 returning {Columns}", userId, id, published ? "published" : "draft", ask, published);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            return await r.ReadAsync(ct) ? Read(r) : null;
        }, ct);
        directory.Invalidate();
        signal.Wake();
        return site;
    }

    /// <summary>The ids of every site of a person (for the clean-up when the person is deleted); the statement names the owner (DATA-03).</summary>
    public Task<List<Guid>> IdsOfAsync(Guid userId, CancellationToken ct = default) =>
        db.QueryAsync("select id from sites where user_id = $1", r => r.GetGuid(0), ct, userId);

    /// <summary>Deletes the site and its folder, at a time when no change of its files is running. A route the site had at the proxy is queued for removal.</summary>
    public Task<bool> DeleteAsync(Guid userId, Guid id, CancellationToken ct = default) =>
        files.ExclusiveAsync(id, async () =>
        {
            var domain = await routes.DomainAsync(ct);
            var kept = await versions.ContentsOfSiteAsync(id, ct);   // the states go with the row; their contents go below when no other state uses them
            var deleted = await db.InTransactionAsync(async (conn, tx) =>
            {
                string? name = null; var hadRoute = false;
                await using (var cmd = conn.Cmd(tx, "select name, route_state <> 'none' or route_want <> 'none' from sites where user_id = $1 and id = $2 for update", userId, id))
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
