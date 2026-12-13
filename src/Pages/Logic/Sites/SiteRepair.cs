using System.Security.Cryptography;
using Base.Data;
using Npgsql;

namespace Pages.Sites;

/// <summary>
/// Brings the folders and the index of the sites back together at start: what a cut connection or a crash may have left. The repair never deletes a file.
/// A move cut in two (the booking at one path, the file at another) is healed: a file the index does not know takes over the booking without a file that has
/// the same SHA-256. Every other file the index does not know, <c>.upload-*</c> leftovers and folders that are no site's are moved into the quarantine folder
/// (<see cref="SiteFolders.Quarantine"/>, never served), where a person can take them back. Index rows without a file are dropped.
/// </summary>
public static class SiteRepair
{
    public sealed record Plan(List<(Guid Site, string From, string To)> HealRows, List<string> QuarantineFiles, List<(Guid Site, string Path)> DeleteRows, List<string> QuarantineFolders)
    {
        /// <summary>A <c>.old-*</c> file (the old content of an overwrite that did not finish) and the booked path it goes back to.</summary>
        public List<(string From, string To)> RestoreFiles { get; } = [];

        public bool Empty => RestoreFiles.Count == 0 && HealRows.Count == 0 && QuarantineFiles.Count == 0 && DeleteRows.Count == 0 && QuarantineFolders.Count == 0;
    }

    /// <summary>
    /// What has to change, looked at only (nothing is touched; a file is read only to hash it when its site has a booking without a file). Links are neither
    /// followed nor moved. The index is, per site, the booked paths with their SHA-256.
    /// </summary>
    public static Plan Make(string root, IReadOnlyDictionary<Guid, Dictionary<string, byte[]>> index)
    {
        var plan = new Plan([], [], [], []);
        if (NoBookedFolder(root, index)) return plan;
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        var known = new HashSet<Guid>();
        if (Directory.Exists(root))
            foreach (var dir in Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal))
            {
                if (!Guid.TryParseExact(Path.GetFileName(dir), "N", out var id) || !index.TryGetValue(id, out var rows)) { plan.QuarantineFolders.Add(dir); continue; }
                known.Add(id);
                // the bookings of this site whose file is missing, by their hash: the candidates a stray file may belong to
                var missing = new Dictionary<string, Queue<string>>();
                foreach (var (path, sha) in rows.OrderBy(r => r.Key, StringComparer.Ordinal))
                    if (!File.Exists(Path.Combine(dir, path.Replace('/', Path.DirectorySeparatorChar))))
                    {
                        var key = Convert.ToHexString(sha);
                        if (!missing.TryGetValue(key, out var q)) missing[key] = q = new();
                        q.Enqueue(path);
                    }
                foreach (var file in Directory.EnumerateFiles(dir, "*", options).Order(StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(dir, file).Replace(Path.DirectorySeparatorChar, '/');
                    if (rows.ContainsKey(rel)) continue;
                    var upload = Path.GetFileName(file).StartsWith(".upload-", StringComparison.Ordinal);
                    // the old file of an overwrite cut in two (see SiteFileStore.WriteAsync): it goes back to the booked path whose hash it has
                    if (Path.GetFileName(file).StartsWith(".old-", StringComparison.Ordinal) && missing.Count > 0 && missing.TryGetValue(Hash(file), out var wanted) && wanted.Count > 0)
                    {
                        plan.RestoreFiles.Add((file, Path.Combine(dir, wanted.Dequeue().Replace('/', Path.DirectorySeparatorChar))));
                        continue;
                    }
                    // same content as a booking without a file: the other half of a move; equal hashes are equal content, so any of them may take it
                    if (!upload && missing.Count > 0 && SitePaths.Normalize(rel) == rel && missing.TryGetValue(Hash(file), out var owners) && owners.Count > 0)
                        plan.HealRows.Add((id, owners.Dequeue(), rel));
                    else plan.QuarantineFiles.Add(file);
                }
                foreach (var q in missing.Values) foreach (var path in q) plan.DeleteRows.Add((id, path));
            }
        foreach (var (id, rows) in index)
            if (!known.Contains(id))
                foreach (var path in rows.Keys.Order(StringComparer.Ordinal)) plan.DeleteRows.Add((id, path));
        return plan;
    }

    /// <summary>True when the index holds bookings but none of the sites that have some has its folder (the root is missing, or the files are not restored yet): then nothing is planned, a lost folder must not take the index with it.</summary>
    public static bool NoBookedFolder(string root, IReadOnlyDictionary<Guid, Dictionary<string, byte[]>> index) =>
        index.Any(s => s.Value.Count > 0) && !index.Any(s => s.Value.Count > 0 && Directory.Exists(Path.Combine(root, s.Key.ToString("N"))));

    private static string Hash(string file)
    {
        try { using var s = File.OpenRead(file); return Convert.ToHexString(SHA256.HashData(s)); }
        catch (IOException) { return ""; }
        catch (UnauthorizedAccessException) { return ""; }
    }

    public static async Task RunAsync(NpgsqlDataSource db, SiteFolders folders, TimeProvider clock, ILogger log, CancellationToken ct = default)
    {
        var index = new Dictionary<Guid, Dictionary<string, byte[]>>();
        foreach (var id in await db.QueryAsync("select id from sites", r => r.GetGuid(0), ct)) index[id] = [];
        foreach (var (site, path, sha) in await db.QueryAsync("select site_id, path, sha256 from site_files", r => (r.GetGuid(0), r.GetString(1), (byte[])r[2]), ct))
            index[site][path] = sha;

        if (NoBookedFolder(folders.Root, index))
        {
            log.LogError("Repair of the sites skipped: the index holds bookings but no booked site has a folder under {Root}; nothing was changed", folders.Root);
            return;
        }
        var plan = Make(folders.Root, index);
        if (plan.Empty) return;

        // the bookings first: a healed row points at a file that is there, a dropped row at one that is not
        await db.InTransactionAsync(async (conn, tx) =>
        {
            foreach (var (site, from, to) in plan.HealRows) await conn.ExecAsync(tx, "update site_files set path = $3 where site_id = $1 and path = $2", ct, site, from, to);
            foreach (var (site, path) in plan.DeleteRows) await conn.ExecAsync(tx, "delete from site_files where site_id = $1 and path = $2", ct, site, path);
            foreach (var site in plan.DeleteRows.Select(r => r.Site).Distinct().Where(index.ContainsKey))
                await conn.ExecAsync(tx, "update sites set bytes = (select coalesce(sum(bytes), 0) from site_files where site_id = $1), files = (select count(*) from site_files where site_id = $1) where id = $1", ct, site);
            return 0;
        }, ct);

        foreach (var (from, to) in plan.RestoreFiles) { Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.Move(from, to); }
        var shelf = Path.Combine(folders.Quarantine, clock.GetUtcNow().ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
        foreach (var f in plan.QuarantineFiles) Shelve(folders.Root, shelf, f, folder: false);
        foreach (var d in plan.QuarantineFolders) Shelve(folders.Root, shelf, d, folder: true);
        log.LogWarning("Repair of the sites: {Healed} move(s) cut in two healed, {Restored} old file(s) of an overwrite put back, {Files} file(s) without a booking and {Folders} folder(s) of no site moved to {Shelf}, {Rows} booking(s) without a file dropped",
            plan.HealRows.Count, plan.RestoreFiles.Count, plan.QuarantineFiles.Count, plan.QuarantineFolders.Count, plan.QuarantineFiles.Count + plan.QuarantineFolders.Count > 0 ? shelf : "-", plan.DeleteRows.Count);
    }

    // keeps the place under the sites' root (<site id>/<path>), so a person sees where a file came from
    private static void Shelve(string root, string shelf, string full, bool folder)
    {
        var target = Path.Combine(shelf, Path.GetRelativePath(root, full));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (folder) Directory.Move(full, target); else File.Move(full, target);
    }
}
