namespace Pages.Proxy;

/// <summary>The one background job: steps the engine and sleeps for as long as it says, or until somebody wakes it (publish, take back, rename, delete, settings).</summary>
public sealed class RouteJob(RouteEngine engine, RouteSignal signal, ILogger<RouteJob> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            TimeSpan delay;
            try { delay = await engine.StepAsync(stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception e)
            {
                // a failure of the database or a bug: logged by kind, tried again later; the sites keep serving whatever happens here
                log.LogError("The route job failed ({Kind})", e.GetType().Name);
                delay = TimeSpan.FromSeconds(30);
            }
            if (delay <= TimeSpan.Zero) { await Task.Yield(); continue; }
            try { await signal.WaitAsync(delay, stop); }
            catch (OperationCanceledException) { return; }
        }
    }
}
