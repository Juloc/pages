using Base.Web;

namespace Pages.Sites;

/// <summary>The end of the bin of the sites: at start and once an hour the sites that have been deleted for 30 days are deleted for good, with their files and states (<see cref="SiteStore.PurgeBinAsync"/>; the base's bin worker removes rows only). What the sites of a deleted person left behind is cleared here too, if that did not happen at the delete.</summary>
public sealed class SiteBinWorker(SiteStore store, TimeProvider clock, ILogger<SiteBinWorker> log, ErrorBuffer? errors = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            do
            {
                try
                {
                    await store.ClearLeftoversAsync(stop);
                    await store.PurgeBinAsync(clock.GetUtcNow(), stop);
                }
                catch (Exception e) when (!stop.IsCancellationRequested)
                {
                    log.LogError("The bin of the sites could not be emptied ({Kind}); it is tried again in an hour.", e.GetType().Name);
                    errors?.Worker(nameof(SiteBinWorker), e);
                }
            }
            while (await timer.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }
}
