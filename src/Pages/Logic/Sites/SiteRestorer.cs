using Base.Core;

namespace Pages.Sites;

/// <summary>
/// Brings the files of a site to exactly the files of a saved state (<c>undo_site_change</c>, <c>restore_site_version</c>). It is one change like any other, so it saves a new state of its own and what it replaces is kept first;
/// nothing is ever lost by going back. Everything that is needed is checked before the first file is touched: every content of the target must be kept (or still be the live file). The files that are not in the target go first
/// (so a file and a folder of the same name cannot be in the way), then the missing and changed files are written. A failure midway leaves the files as they are then and books a state of what was done.
/// </summary>
public sealed class SiteRestorer(SiteFileStore files, SiteVersionStore versions, SiteFolders folders)
{
    /// <summary>
    /// <paramref name="mustBe"/>, when given, is the list the site has to be at right now (an undo is only allowed while the site is still as the change left it): otherwise <c>site.changed_since</c> and nothing is touched.
    /// </summary>
    public async Task<Result<BackOutcome>> BringBackAsync(Guid userId, Guid siteId, IReadOnlyList<StateFile> target, IReadOnlyList<StateFile>? mustBe, string via, CancellationToken ct, string? by = null)
    {
        var done = await files.ChangeAsync<(Error? Error, StateDiff? Diff)>(userId, siteId, via, async change =>
        {
            if (mustBe is not null && !SiteVersionStore.Same(change.Before, mustBe))
                return (Error.Conflict("site.changed_since", "The files of the site changed after that state; it cannot be taken back without losing what came later. Use restore_site_version to bring back a state on purpose."), null);
            var diff = SiteVersionStore.Diff(change.Before, target);
            var live = change.Before.GroupBy(f => Convert.ToHexString(f.Sha256)).ToDictionary(g => g.Key, g => g.First().Path);
            foreach (var path in diff.Added.Concat(diff.Changed))
            {
                var file = target.First(f => f.Path == path);
                if (!versions.HasContent(file.Sha256) && !(live.TryGetValue(Convert.ToHexString(file.Sha256), out var at) && SitePaths.ResolveReal(folders.Of(siteId), at) is { } full && File.Exists(full)))
                    return (Error.Conflict("site.version_incomplete", $"The content of {path} is no longer kept: that state cannot be brought back. Nothing was changed."), null);
            }
            foreach (var path in diff.Removed)
                await change.DeleteAsync(path);
            foreach (var path in diff.Added.Concat(diff.Changed))
            {
                var file = target.First(f => f.Path == path);
                await using var stream = Open(siteId, file.Sha256, live);
                if (stream is null) return (Error.Conflict("site.version_incomplete", $"The content of {path} is no longer kept: the site is partly brought back (see its states)."), diff);
                var written = await change.WriteAsync(path, stream, file.Bytes);
                if (!written.Ok) return (written.Error, diff);
            }
            return (null, diff);
        }, ct, by);
        if (done.Value.Error is { } error) return error;
        var d = done.Value.Diff!;
        return new BackOutcome(done.State, d.Added.Count, d.Changed.Count, d.Removed.Count);
    }

    // the kept content first; else the live file that still has it (a file that was changed meanwhile was kept when it changed)
    private Stream? Open(Guid siteId, byte[] sha, Dictionary<string, string> live)
    {
        if (versions.OpenContent(sha) is { } kept) return kept;
        return live.TryGetValue(Convert.ToHexString(sha), out var path) && SitePaths.ResolveReal(folders.Of(siteId), path) is { } full && File.Exists(full)
            ? new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920, useAsync: true)
            : null;
    }
}
