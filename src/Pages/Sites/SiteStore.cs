using Base.Core;
using Base.Data;
using Npgsql;

namespace Pages.Sites;

public sealed record Site(Guid Id, string Name, string State, bool External, string RouteState, string? RouteNote, long Bytes, int Files, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>The sites of a person. Every statement names the owner (DATA-03).</summary>
public sealed class SiteStore(NpgsqlDataSource db, SiteFolders folders, Pages.Serving.SiteDirectory directory, SiteFileStore files)
{
    private const string Columns = "id, name, state, external, route_state, route_note, bytes, files, created_at, updated_at";

    private static Site Read(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetBoolean(3), r.GetString(4), r.TextOrNull(5), r.GetInt64(6), r.GetInt32(7), r.Time(8), r.Time(9));

    public Task<List<Site>> ListAsync(Guid userId, CancellationToken ct = default) =>
        db.QueryAsync($"select {Columns} from sites where user_id = $1 order by name", Read, ct, userId);

    public Task<Site?> FindAsync(Guid userId, Guid id, CancellationToken ct = default) =>
        db.FirstAsync($"select {Columns} from sites where user_id = $1 and id = $2", Read, ct, userId, id);

    /// <summary>Makes the site and its folder with the start template. A taken name is a conflict.</summary>
    public async Task<Result<Site>> CreateAsync(Guid userId, string name, CancellationToken ct = default)
    {
        var id = Ids.New();
        var (bytes, sha) = folders.CreateFromTemplate(id);
        try
        {
            return await db.InTransactionAsync<Result<Site>>(async (conn, tx) =>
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
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            folders.Delete(id);
            return Error.Conflict("name_taken", "That name is taken.");
        }
        catch { folders.Delete(id); throw; }
    }

    public async Task<Result<Site>> UpdateAsync(Guid userId, Guid id, string? name, bool? external, CancellationToken ct = default)
    {
        try
        {
            var site = await db.FirstAsync(
                $"update sites set name = coalesce($3, name), external = coalesce($4, external), updated_at = now() where user_id = $1 and id = $2 returning {Columns}",
                Read, ct, userId, id, name, external);
            directory.Invalidate();
            return site is null ? Error.NotFound() : site;
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Error.Conflict("name_taken", "That name is taken.");
        }
    }

    /// <summary>Publishes or takes back a site. The route state stays "none": the route is added by hand until the proxy app can be asked (milestone 3).</summary>
    public async Task<Site?> SetStateAsync(Guid userId, Guid id, bool published, CancellationToken ct = default)
    {
        var site = await db.FirstAsync(
            $"update sites set state = $3, updated_at = now() where user_id = $1 and id = $2 returning {Columns}", Read, ct, userId, id, published ? "published" : "draft");
        directory.Invalidate();
        return site;
    }

    /// <summary>Deletes the site and its folder, at a time when no change of its files is running.</summary>
    public Task<bool> DeleteAsync(Guid userId, Guid id, CancellationToken ct = default) =>
        files.ExclusiveAsync(id, async () =>
        {
            if (await db.ExecAsync("delete from sites where user_id = $1 and id = $2", ct, userId, id) != 1) return false;
            folders.Delete(id);
            directory.Invalidate();
            return true;
        }, ct);
}
