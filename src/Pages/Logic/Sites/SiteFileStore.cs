using System.Collections.Concurrent;
using System.Security.Cryptography;
using Base.Core;
using Base.Data;
using Npgsql;

namespace Pages.Sites;

public sealed record SiteFile(string Path, long Bytes, string Type);

/// <summary>
/// The files of a site: the folder on disk holds the content, the table <c>site_files</c> the facts (path, size, type, hash) and the totals of the site.
/// Changes of one site run one at a time. A write goes to a temporary file in the site's folder (a dot-file, so it is never served or indexed) and is
/// renamed into place, so nobody sees half a file.
/// </summary>
public sealed class SiteFileStore(NpgsqlDataSource db, SiteFolders folders)
{
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> Locks = new();

    private static SiteFile Read(NpgsqlDataReader r) => new(r.GetString(0), r.GetInt64(1), r.GetString(2));

    // the type is worked out from the path as it is now: a file renamed from x.html to x.png is a picture
    public async Task<List<SiteFile>> ListAsync(Guid siteId, CancellationToken ct = default) =>
        [.. (await db.QueryAsync("select path, bytes, type from site_files where site_id = $1 order by path", Read, ct, siteId)).Select(f => f with { Type = ContentTypes.For(f.Path) })];

    /// <summary>Runs one change of a site at a time (also used by the deletion of the whole site).</summary>
    public async Task<T> ExclusiveAsync<T>(Guid siteId, Func<Task<T>> work, CancellationToken ct) => await Exclusive(siteId, work, ct);

    private async Task<T> Exclusive<T>(Guid siteId, Func<Task<T>> work, CancellationToken ct)
    {
        var gate = Locks.GetOrAdd(siteId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try { return await work(); } finally { gate.Release(); }
    }

    private const string Totals =
        "update sites set bytes = (select coalesce(sum(bytes), 0) from site_files where site_id = $1), files = (select count(*) from site_files where site_id = $1), updated_at = now() where id = $1";

    /// <summary>The file for reading (the editor, a download), or null.</summary>
    public async Task<(string FullPath, SiteFile File)?> OpenAsync(Guid siteId, string path, CancellationToken ct = default)
    {
        var file = await db.FirstAsync("select path, bytes, type from site_files where site_id = $1 and path = $2", Read, ct, siteId, path);
        if (file is null || SitePaths.ResolveReal(folders.Of(siteId), path) is not { } full || !File.Exists(full)) return null;
        return (full, file);
    }

    /// <summary>Writes the body as the file. The limits are checked before and while it streams in.</summary>
    public Task<Result<SiteFile>> WriteAsync(Guid siteId, string path, Stream body, long? declaredLength, CancellationToken ct = default) =>
        Exclusive<Result<SiteFile>>(siteId, async () =>
        {
            var dir = folders.Of(siteId);
            if (SitePaths.ResolveReal(dir, path) is not { } target) return Error.Invalid("path_invalid", "The path is not allowed.");

            var site = await db.QueryAsync("select bytes, files from sites where id = $1", r => (Bytes: r.GetInt64(0), Files: r.GetInt32(1)), ct, siteId);
            if (site.Count == 0) return Error.NotFound();
            var old = await db.ScalarAsync<long?>("select bytes from site_files where site_id = $1 and path = $2", ct, siteId, path);
            // a file cannot sit where a folder is, nor a folder where a file is
            if (await db.ScalarAsync<bool>(
                    "select exists (select 1 from site_files where site_id = $1 and (path like $2 escape '\\' or $3 like replace(replace(replace(path, '\\', '\\\\'), '%', '\\%'), '_', '\\_') || '/%' escape '\\'))",
                    ct, siteId, Like(path) + "/%", path))
                return Error.Conflict("path_conflict", "A file and a folder cannot share a name.");

            if (SiteLimits.Check(declaredLength ?? 0, site[0].Bytes, site[0].Files, old) is { } early) return Fail(early);

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var temp = Path.Combine(Path.GetDirectoryName(target)!, ".upload-" + Guid.NewGuid().ToString("N"));
            long size = 0;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            try
            {
                await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    var buffer = new byte[81920];
                    int n;
                    while ((n = await body.ReadAsync(buffer, ct)) > 0)
                    {
                        size += n;
                        if (SiteLimits.Check(size, site[0].Bytes, site[0].Files, old) is { } code) { output.Close(); File.Delete(temp); return Fail(code); }
                        hash.AppendData(buffer, 0, n);
                        await output.WriteAsync(buffer.AsMemory(0, n), ct);
                    }
                }
                var type = ContentTypes.For(path);
                // the body is in: from here on the request cannot cut the booking in two (the file in place, the index not); a token of our own
                using var own = new CancellationTokenSource(TimeSpan.FromMinutes(1));
                var bt = own.Token;
                await db.InTransactionAsync(async (conn, tx) =>
                {
                    await conn.ExecAsync(tx,
                        "insert into site_files (site_id, path, bytes, type, sha256) values ($1, $2, $3, $4, $5) on conflict (site_id, path) do update set bytes = $3, type = $4, sha256 = $5",
                        bt, siteId, path, size, type, hash.GetHashAndReset());
                    await conn.ExecAsync(tx, Totals, bt, siteId);
                    File.Move(temp, target, overwrite: true);       // last, inside the transaction: if it fails nothing is booked
                }, bt);
                return new SiteFile(path, size, type);
            }
            catch { if (File.Exists(temp)) File.Delete(temp); throw; }
        }, ct);

    /// <summary>Deletes a file, or a folder with everything in it. False when there is nothing at the path.</summary>
    public Task<bool> DeleteAsync(Guid siteId, string path, CancellationToken ct = default) =>
        Exclusive(siteId, async () =>
        {
            var dir = folders.Of(siteId);
            if (SitePaths.ResolveReal(dir, path) is not { } target) return false;
            using var own = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            var bt = own.Token;
            var removed = await db.InTransactionAsync(async (conn, tx) =>
            {
                var n = await conn.ExecAsync(tx, "delete from site_files where site_id = $1 and (path = $2 or path like $3 escape '\\')", bt, siteId, path, Like(path) + "/%");
                if (n > 0) await conn.ExecAsync(tx, Totals, bt, siteId);
                return n;
            }, bt);
            if (removed == 0) return false;
            if (File.Exists(target)) File.Delete(target); else if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
            PruneEmptyParents(dir, target);
            return true;
        }, ct);

    /// <summary>Renames or moves a file or a folder. Nothing is overwritten: a taken target is a conflict.</summary>
    public Task<Result> MoveAsync(Guid siteId, string from, string to, CancellationToken ct = default) =>
        Exclusive<Result>(siteId, async () =>
        {
            var dir = folders.Of(siteId);
            if (SitePaths.ResolveReal(dir, from) is not { } source || SitePaths.ResolveReal(dir, to) is not { } target) return Error.Invalid("path_invalid", "The path is not allowed.");
            if (to == from || to.StartsWith(from + "/", StringComparison.Ordinal)) return Error.Invalid("path_invalid", "The path is not allowed.");
            var moving = await db.QueryAsync("select path from site_files where site_id = $1 and (path = $2 or path like $3 escape '\\')", r => r.GetString(0), ct, siteId, from, Like(from) + "/%");
            if (moving.Count == 0) return Error.NotFound();
            // a folder moved deeper must not make paths that are too long, or that could never have been uploaded
            if (moving.Any(old => SitePaths.Normalize(to + old[from.Length..]) is null)) return Error.Invalid("path_invalid", "The path is not allowed.");
            if (await db.ScalarAsync<bool>(
                    "select exists (select 1 from site_files where site_id = $1 and (path = $2 or path like $3 escape '\\' or $2 like replace(replace(replace(path, '\\', '\\\\'), '%', '\\%'), '_', '\\_') || '/%' escape '\\'))",
                    ct, siteId, to, Like(to) + "/%"))
                return Error.Conflict("path_conflict", "That name is taken.");

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var own = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            var bt = own.Token;
            // the new path = the target + what followed the old one (nothing for a file, "/…" for a folder)
            const string Rebook = "update site_files set path = $3 || substr(path, length($2) + 1) where site_id = $1 and (path = $2 or path like $4 escape '\\')";
            // the booking is committed first, then the file moves: a crash in between leaves a booking without a file and a file without a booking of the
            // same content, which the start-up repair heals by the hash (SiteRepair). The other order lost the file when the commit did not happen.
            await db.InTransactionAsync(async (conn, tx) => { await conn.ExecAsync(tx, Rebook, bt, siteId, from, to, Like(from) + "/%"); }, bt);
            try
            {
                if (File.Exists(source)) File.Move(source, target); else Directory.Move(source, target);
            }
            catch
            {
                // the move failed with the app still running: the booking goes back, so index and folder agree again
                await db.InTransactionAsync(async (conn, tx) => { await conn.ExecAsync(tx, Rebook, bt, siteId, to, from, Like(to) + "/%"); }, CancellationToken.None);
                throw;
            }
            PruneEmptyParents(dir, source);
            return Result.Success;
        }, ct);

    private static Result<SiteFile> Fail(string code) =>
        new Error(ErrorKind.TooLarge, code, "A limit of the site is reached.");

    private static string Like(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static void PruneEmptyParents(string root, string removed)
    {
        root = Path.GetFullPath(root);
        for (var d = Path.GetDirectoryName(removed); d is not null && d.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal); d = Path.GetDirectoryName(d))
        {
            if (!Directory.Exists(d) || Directory.EnumerateFileSystemEntries(d).Any()) break;
            Directory.Delete(d);
        }
    }
}
