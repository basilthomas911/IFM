using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Retains the original Run for the source writer, independently of the creating call scope.</summary>
public static class EsDailyResidentSourceWriter
{
    public static async Task RunAsync(EsDailyExecutionSourceBuffer buffer, IEsDailyExecutionActorRunLease run,
        Func<IReadOnlyList<EsDailyTradeExecutionChangedEvent>, CancellationToken, Task> commit,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(commit);
        // Buffer preserves the admitting frame. Enter inside its callback so an expired
        // ambient creation/frame Run can never select a database for this writer.
        using (run)
            await buffer.RunWriterAsync(async (events, ct) =>
            {
                using var scope = run.Enter();
                await commit(events, ct).ConfigureAwait(false);
            }, token).ConfigureAwait(false);
    }
}
