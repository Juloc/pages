using Base.Web;
using Pages.Sites;

namespace Pages.Proxy;

/// <summary>The one background job: steps the engine sends the notices that are due, and sleeps for as long as they say, or until somebody wakes it (publish, take back, rename, delete, settings).</summary>
public sealed class RouteJob(RouteEngine engine, RouteSignal signal, RouteStore routes, RouteNotices notices, LiveHub live, ILogger<RouteJob> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var seen = routes.Changes;
        while (!stop.IsCancellationRequested)
        {
            TimeSpan delay;
            try
            {
                delay = await engine.StepAsync(stop);
                var certificate = await notices.SendAsync(stop);      // after the step: its writes are committed, and a certificate becomes due while nothing else happens
                if (certificate < delay) delay = certificate;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception e)
            {
                // a failure of the database or a bug: logged by kind, tried again later; the sites keep serving whatever happens here
                log.LogError("The route job failed ({Kind})", e.GetType().Name);
                delay = TimeSpan.FromSeconds(30);
            }
            // a state of a route changed: the open pages of the sites ask their region again (without script they show the state of their load and "Check now")
            if (routes.Changes != seen) { seen = routes.Changes; live.PublishRegion(RouteLive.Topic, RouteLive.Region); }
            if (delay <= TimeSpan.Zero) { await Task.Yield(); continue; }
            try { await signal.WaitAsync(delay, stop); }
            catch (OperationCanceledException) { return; }
        }
    }
}
