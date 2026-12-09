using TomasAI.IFM.Application.Backtesting.Replay;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>The actual host's source gate. No hosted actor/application/history/
/// capital/Ready operation is invoked until provider-free source checks finish.</summary>
public static class ReplayApplicationStartupGate
{
    public static async Task RunAsync(IReplayApplicationRun? run, IServiceProvider services, ReplayTimeProvider clock,
        Func<Task> startHostAndApplication, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (run is not null) await run.PrepareSourcesAsync(services, clock, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        await startHostAndApplication().ConfigureAwait(false);
    }

    /// <summary>Deferred callbacks prevent resolving unstarted actor services
    /// during source rejection. Owned native/provider disposal remains mandatory.</summary>
    public static async Task StopStartedHostAsync(bool hostStartupAttempted, Func<Task> actors,
        Func<Task> supervisor, Func<Task> host)
    {
        if (!hostStartupAttempted) return;
        await actors().ConfigureAwait(false);
        await supervisor().ConfigureAwait(false);
        await host().ConfigureAwait(false);
    }
}
