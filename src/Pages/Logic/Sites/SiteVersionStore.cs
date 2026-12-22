using System.Security.Cryptography;
using Base.Core;
using Base.Data;
using Npgsql;

namespace Pages.Sites;

/// <summary>One file of a state: the path, the SHA-256 of its content and its size.</summary>
public sealed record StateFile(string Path, byte[] Sha256, long Bytes);

/// <summary>The row of a state without its files: where it belongs and where it stands in the order of its site.</summary>
public sealed record StateRef(Guid Id, Guid SiteId, long Seq, string Via, DateTimeOffset At);

/// <summary>What one state changed against the one before it: the paths.</summary>
public sealed record StateDiff(IReadOnlyList<string> Added, IReadOnlyList<string> Changed, IReadOnlyList<string> Removed);

/// <summary>
/// The states ("Stände") of the sites. A state is the whole list path to SHA-256 after one change of a site's files, saved in the tables <c>site_versions</c> and <c>site_version_files</c>.
/// The content of a file that is replaced or removed is first copied to <see cref="SiteFolders.Versions"/> (one file per hash, written to a temporary name and renamed into place, as the
/// store writes a file); a file that is still as the state says needs no copy, it is the live file. Every statement names the person through the site (DATA-03): a state of somebody
/// else is found nowhere. Kept: the newest <see cref="KeepLast"/> states of a site and every state younger than <see cref="KeepDays"/> days; the contents no state uses are removed with them.
/// </summary>
public sealed class SiteVersionStore(NpgsqlDataSource db, SiteFolders folders)
{
    public const int KeepLast = 20;
    public const int KeepDays = 30;

    // preserving a content and cleaning up contents take turns, and a content that a running change has just saved is pinned until its state is booked: so a clean-up never removes what a state about to be booked needs
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private readonly Dictionary<string, int> _pinned = [];

    /// <summary>"The site $1 is the person's", with the person as parameter number <paramref name="n"/>.</summary>
    private static string Mine(string site, int n) => $"exists (select 1 from sites s where s.id = {site} and s.user_id = ${n} and s.deleted_at is null)";

    // ---- lists ----

    /// <summary>The files of a site as the index has them now.</summary>
    public async Task<List<StateFile>> SnapshotAsync(Guid userId, Guid siteId, CancellationToken ct = default) =>
        await db.QueryAsync($"select path, sha256, bytes from site_files where site_id = $1 and {Mine("$1", 2)} order by path", ReadFile, ct, siteId, userId);

    private static StateFile ReadFile(NpgsqlDataReader r) => new(r.GetString(0), r.GetFieldValue<byte[]>(1), r.GetInt64(2));

    /// <summary>True when both lists hold the same paths with the same contents.</summary>
    public static bool Same(IReadOnlyList<StateFile> a, IReadOnlyList<StateFile> b)
    {
        if (a.Count != b.Count) return false;
        var map = b.ToDictionary(f => f.Path, f => f.Sha256, StringComparer.Ordinal);
        return a.All(f => map.TryGetValue(f.Path, out var sha) && sha.AsSpan().SequenceEqual(f.Sha256));
    }

    /// <summary>The paths added, changed and removed going from <paramref name="before"/> to <paramref name="after"/> (sorted).</summary>
    public static StateDiff Diff(IReadOnlyList<StateFile> before, IReadOnlyList<StateFile> after)
    {
        var old = before.ToDictionary(f => f.Path, f => f.Sha256, StringComparer.Ordinal);
        var now = after.ToDictionary(f => f.Path, f => f.Sha256, StringComparer.Ordinal);
        var added = now.Keys.Where(p => !old.ContainsKey(p)).Order(StringComparer.Ordinal).ToList();
        var changed = now.Where(kv => old.TryGetValue(kv.Key, out var sha) && !sha.AsSpan().SequenceEqual(kv.Value)).Select(kv => kv.Key).Order(StringComparer.Ordinal).ToList();
        var removed = old.Keys.Where(p => !now.ContainsKey(p)).Order(StringComparer.Ordinal).ToList();
        return new StateDiff(added, changed, removed);
    }

    /// <summary>The states of a site, newest first; an empty list for a site that is not the person's.</summary>
    public Task<List<SiteState>> ListAsync(Guid userId, Guid siteId, int limit = 200, CancellationToken ct = default) =>
        db.QueryAsync(
            $"select v.id, v.created_at, v.via, v.added, v.changed, v.removed, (select count(*) from site_version_files f where f.version_id = v.id) from site_versions v where v.site_id = $1 and {Mine("$1", 2)} order by v.seq desc limit $3",
            r => new SiteState(r.GetGuid(0), r.Time(1), r.GetString(2), r.GetInt32(3), r.GetInt32(4), r.GetInt32(5), (int)r.GetInt64(6)), ct, siteId, userId, limit);

    /// <summary>One state of a person's sites, or null (also for a state of somebody else).</summary>
    public Task<StateRef?> FindAsync(Guid userId, Guid stateId, CancellationToken ct = default) =>
        db.FirstAsync("select v.id, v.site_id, v.seq, v.via, v.created_at from site_versions v where v.id = $1 and " + Mine("v.site_id", 2), r => new StateRef(r.GetGuid(0), r.GetGuid(1), r.GetInt64(2), r.GetString(3), r.Time(4)), ct, stateId, userId);

    /// <summary>The state of the same site just before this one, or null for the first.</summary>
    public Task<StateRef?> PreviousAsync(Guid userId, StateRef of, CancellationToken ct = default) =>
        db.FirstAsync("select v.id, v.site_id, v.seq, v.via, v.created_at from site_versions v where v.site_id = $1 and v.seq < $2 and " + Mine("v.site_id", 3) + " order by v.seq desc limit 1",
            r => new StateRef(r.GetGuid(0), r.GetGuid(1), r.GetInt64(2), r.GetString(3), r.Time(4)), ct, of.SiteId, of.Seq, userId);

    /// <summary>The files of a state (of a person's site).</summary>
    public Task<List<StateFile>> FilesOfAsync(Guid userId, Guid stateId, CancellationToken ct = default) =>
        db.QueryAsync("select f.path, f.sha256, f.bytes from site_version_files f join site_versions v on v.id = f.version_id where f.version_id = $1 and " + Mine("v.site_id", 2) + " order by f.path", ReadFile, ct, stateId, userId);

    // ---- booking ----

    /// <summary>
    /// Books the state after a change, when the files are not as <paramref name="before"/> any more. A site that has no state yet, or whose last state is not <paramref name="before"/> (something changed outside),
    /// first gets a state of <paramref name="before"/> (via <c>initial</c> or <c>outside</c>), so the change can be taken back. Returns the new state's id, or null when nothing changed (no state is made).
    /// Prunes the site's old states afterwards.
    /// </summary>
    public async Task<Guid?> RecordAsync(Guid userId, Guid siteId, IReadOnlyList<StateFile> before, string via, CancellationToken ct = default, string? by = null)
    {
        var after = await SnapshotAsync(userId, siteId, ct);
        if (Same(before, after)) return null;
        var id = Ids.New();
        var booked = await db.InTransactionAsync(async (conn, tx) =>
        {
            // the site row is the lock of the booking: two changes of one site never interleave their states
            await using (var lockCmd = conn.Cmd(tx, "select 1 from sites where id = $1 and user_id = $2 and deleted_at is null for update", siteId, userId))
                if (await lockCmd.ExecuteScalarAsync(ct) is null) return false;
            Guid? latest = await conn.Cmd(tx, "select id from site_versions where site_id = $1 order by seq desc limit 1", siteId).ExecuteScalarAsync(ct) is Guid g ? g : null;
            List<StateFile>? latestFiles = null;
            if (latest is { } l)
            {
                await using var cmd = conn.Cmd(tx, "select path, sha256, bytes from site_version_files where version_id = $1", l);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                latestFiles = [];
                while (await r.ReadAsync(ct)) latestFiles.Add(ReadFile(r));
            }
            if (latestFiles is null || !Same(latestFiles, before))
            {
                var diff = latestFiles is null ? new StateDiff([.. before.Select(f => f.Path)], [], []) : Diff(latestFiles, before);
                await InsertAsync(conn, tx, Ids.New(), siteId, userId, latestFiles is null ? "initial" : "outside", null, diff, before, ct);
            }
            await InsertAsync(conn, tx, id, siteId, userId, via, by, Diff(before, after), after, ct);
            return true;
        }, ct);
        if (!booked) return null;
        await PruneAsync(siteId, ct);
        return id;
    }

    private static async Task InsertAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Guid id, Guid siteId, Guid userId, string via, string? by, StateDiff diff, IReadOnlyList<StateFile> files, CancellationToken ct)
    {
        await conn.ExecAsync(tx, "insert into site_versions (id, site_id, user_id, via, added, changed, removed, actor) values ($1, $2, $3, $4, $5, $6, $7, $8)", ct, id, siteId, userId, via, diff.Added.Count, diff.Changed.Count, diff.Removed.Count, by);
        if (files.Count == 0) return;
        await conn.ExecAsync(tx, "insert into site_version_files (version_id, path, sha256, bytes) select $1, p, s, b from unnest($2::text[], $3::bytea[], $4::bigint[]) as t (p, s, b)", ct,
            id, files.Select(f => f.Path).ToArray(), files.Select(f => f.Sha256).ToArray(), files.Select(f => f.Bytes).ToArray());
    }

    // ---- contents ----

    /// <summary>The scope of one change of a site: the contents it saved stay pinned until it is over, so a clean-up cannot remove them before their state is booked.</summary>
    public sealed class Change(SiteVersionStore owner) : IDisposable
    {
        private readonly List<string> _mine = [];

        internal void Pin(string hex)
        {
            lock (owner._pinned) { owner._pinned[hex] = owner._pinned.GetValueOrDefault(hex) + 1; _mine.Add(hex); }
        }

        public void Dispose()
        {
            lock (owner._pinned)
                foreach (var hex in _mine)
                    if (owner._pinned[hex] <= 1) owner._pinned.Remove(hex); else owner._pinned[hex]--;
            _mine.Clear();
        }
    }

    public Change Begin() => new(this);

    private string ContentPath(string hex) => Path.Combine(folders.Versions, hex[..2], hex);

    private static string Hex(byte[] sha) => Convert.ToHexString(sha).ToLowerInvariant();

    /// <summary>Whether the content with this hash is kept.</summary>
    public bool HasContent(byte[] sha) => File.Exists(ContentPath(Hex(sha)));

    /// <summary>Opens a kept content for reading, or null.</summary>
    public Stream? OpenContent(byte[] sha)
    {
        var path = ContentPath(Hex(sha));
        return File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true) : null;
    }

    /// <summary>
    /// Keeps the content of a live file before it is replaced or removed: copied to a temporary name while its hash is worked out, then renamed to its hash (one copy per hash; a content that is kept already is only touched).
    /// Nothing is done for a file that is not there. The content stays pinned for the scope of the change.
    /// </summary>
    public async Task PreserveAsync(Change scope, string fullPath, byte[] sha, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var hex = Hex(sha);
            var dest = ContentPath(hex);
            scope.Pin(hex);
            if (File.Exists(dest)) { File.SetLastWriteTimeUtc(dest, DateTime.UtcNow); return; }
            if (!File.Exists(fullPath)) return;
            var dir = Path.GetDirectoryName(dest)!;
            Directory.CreateDirectory(dir);
            var temp = Path.Combine(dir, ".tmp-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using (var input = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920, useAsync: true))
                await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    var buffer = new byte[81920];
                    int n;
                    while ((n = await input.ReadAsync(buffer, ct)) > 0)
                    {
                        hash.AppendData(buffer, 0, n);
                        await output.WriteAsync(buffer.AsMemory(0, n), ct);
                    }
                }
                // named by what was really read (the index and the disk agree, unless a file was damaged)
                var actual = Hex(hash.GetHashAndReset());
                scope.Pin(actual);
                var target = ContentPath(actual);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Move(temp, target, overwrite: true);
            }
            catch { if (File.Exists(temp)) File.Delete(temp); throw; }
        }
        finally { Gate.Release(); }
    }

    // ---- retention ----

    /// <summary>
    /// Removes the states of a site that are neither among its newest <see cref="KeepLast"/> nor younger than <see cref="KeepDays"/> days, and the contents no state uses any more.
    /// The ages are those of the database clock; <paramref name="now"/> lets a test look from a later day.
    /// </summary>
    public async Task<int> PruneAsync(Guid siteId, CancellationToken ct = default, DateTimeOffset? now = null)
    {
        var cutoff = (now ?? DateTimeOffset.UtcNow).AddDays(-KeepDays);
        var old = await db.QueryAsync("select id from site_versions where site_id = $1 and created_at < $2 and id not in (select id from site_versions where site_id = $1 order by seq desc limit $3)", r => r.GetGuid(0), ct, siteId, cutoff, KeepLast);
        if (old.Count == 0) return 0;
        var ids = old.ToArray();
        var shas = await db.QueryAsync("select distinct sha256 from site_version_files where version_id = any($1)", r => r.GetFieldValue<byte[]>(0), ct, (object)ids);
        await db.ExecAsync("delete from site_versions where id = any($1)", ct, (object)ids);
        await CollectAsync(shas, ct);
        return ids.Length;
    }

    /// <summary>The contents the states of a site use (to be given to <see cref="CollectAsync"/> after the site is deleted).</summary>
    public Task<List<byte[]>> ContentsOfSiteAsync(Guid siteId, CancellationToken ct = default) =>
        db.QueryAsync("select distinct f.sha256 from site_version_files f join site_versions v on v.id = f.version_id where v.site_id = $1", r => r.GetFieldValue<byte[]>(0), ct, siteId);

    /// <summary>Removes the kept contents among <paramref name="candidates"/> that no state uses and no running change has pinned.</summary>
    public async Task CollectAsync(IReadOnlyCollection<byte[]> candidates, CancellationToken ct = default)
    {
        if (candidates.Count == 0) return;
        await Gate.WaitAsync(ct);
        try
        {
            var used = (await db.QueryAsync("select distinct sha256 from site_version_files where sha256 = any($1)", r => Hex(r.GetFieldValue<byte[]>(0)), ct, (object)candidates.ToArray())).ToHashSet();
            foreach (var sha in candidates)
            {
                var hex = Hex(sha);
                if (used.Contains(hex) || IsPinned(hex)) continue;
                var path = ContentPath(hex);
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        finally { Gate.Release(); }
    }

    private bool IsPinned(string hex) { lock (_pinned) return _pinned.ContainsKey(hex); }

    /// <summary>
    /// The clean-up of the whole content folder, run at start: prunes every site, then removes each kept content no state uses (and leftover temporary files) that is older than <paramref name="grace"/>.
    /// </summary>
    public async Task SweepAsync(TimeSpan grace, CancellationToken ct = default)
    {
        foreach (var site in await db.QueryAsync("select distinct site_id from site_versions", r => r.GetGuid(0), ct)) await PruneAsync(site, ct);
        if (!Directory.Exists(folders.Versions)) return;
        await Gate.WaitAsync(ct);
        try
        {
            var used = (await db.QueryAsync("select distinct sha256 from site_version_files", r => Hex(r.GetFieldValue<byte[]>(0)), ct)).ToHashSet();
            var limit = DateTime.UtcNow - grace;
            foreach (var file in Directory.EnumerateFiles(folders.Versions, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetFileName(file);
                if (used.Contains(name) || IsPinned(name) || File.GetLastWriteTimeUtc(file) > limit) continue;
                try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        finally { Gate.Release(); }
    }
}
