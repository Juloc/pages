using Base.Data;
using Npgsql;

namespace Pages.Sites;

/// <summary>
/// Brings the folders and the index of the sites back together at start: what a cut connection or a crash may have left. Files the index does not know
/// (never booked, so never counted) and <c>.upload-*</c> leftovers are removed, index rows without a file are dropped, folders of sites that are gone are removed.
/// </summary>
public static class SiteRepair
{
    public sealed record Plan(List<string> DeleteFiles, List<(Guid Site, string Path)> DeleteRows, List<string> DeleteFolders)
    {
        public bool Empty => DeleteFiles.Count == 0 && DeleteRows.Count == 0 && DeleteFolders.Count == 0;
    }

    /// <summary>What has to change, looked at only (nothing is touched). Links are neither followed nor removed.</summary>
    public static Plan Make(string root, IReadOnlyDictionary<Guid, HashSet<string>> index)
    {
        var plan = new Plan([], [], []);
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        var known = new HashSet<Guid>();
        if (Directory.Exists(root))
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                if (!Guid.TryParseExact(Path.GetFileName(dir), "N", out var id) || !index.ContainsKey(id)) { plan.DeleteFolders.Add(dir); continue; }
                known.Add(id);
                foreach (var file in Directory.EnumerateFiles(dir, "*", options))
                {
                    var rel = Path.GetRelativePath(dir, file).Replace(Path.DirectorySeparatorChar, '/');
                    if (Path.GetFileName(file).StartsWith(".upload-", StringComparison.Ordinal) || !index[id].Contains(rel)) plan.DeleteFiles.Add(file);
                }
            }
        foreach (var (id, paths) in index)
        {
            var dir = Path.Combine(root, id.ToString("N"));
            foreach (var path in paths)
                if (!known.Contains(id) || !File.Exists(Path.Combine(dir, path.Replace('/', Path.DirectorySeparatorChar)))) plan.DeleteRows.Add((id, path));
        }
        return plan;
    }

    public static async Task RunAsync(NpgsqlDataSource db, SiteFolders folders, ILogger log, CancellationToken ct = default)
    {
        var index = new Dictionary<Guid, HashSet<string>>();
        foreach (var id in await db.QueryAsync("select id from sites", r => r.GetGuid(0), ct)) index[id] = [];
        foreach (var (site, path) in await db.QueryAsync("select site_id, path from site_files", r => (r.GetGuid(0), r.GetString(1)), ct)) index[site].Add(path);

        var plan = Make(folders.Root, index);
        if (plan.Empty) return;
        foreach (var f in plan.DeleteFiles) File.Delete(f);
        foreach (var d in plan.DeleteFolders) Directory.Delete(d, recursive: true);
        foreach (var (site, path) in plan.DeleteRows) await db.ExecAsync("delete from site_files where site_id = $1 and path = $2", ct, site, path);
        foreach (var site in plan.DeleteRows.Select(r => r.Site).Distinct())
            await db.ExecAsync("update sites set bytes = (select coalesce(sum(bytes), 0) from site_files where site_id = $1), files = (select count(*) from site_files where site_id = $1) where id = $1", ct, site);
        log.LogWarning("Repair of the sites: {Files} file(s) without a booking removed, {Rows} booking(s) without a file dropped, {Folders} folder(s) of gone sites removed", plan.DeleteFiles.Count, plan.DeleteRows.Count, plan.DeleteFolders.Count);
    }
}
