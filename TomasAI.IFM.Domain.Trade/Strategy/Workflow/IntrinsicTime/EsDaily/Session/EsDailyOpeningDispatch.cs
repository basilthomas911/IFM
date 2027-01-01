using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;

/// <summary>Resident decisions remain evidence. Original live ITI completions own snapshot entry.</summary>
public sealed class EsDailyOpeningDispatch
{
    public EsDailyOpeningDispatch() { }
    public EsDailyOpeningDispatch(IEsDailyOpeningPreparation preparation, IActorService actors) { }
    public Task DispatchAsync(EsDailySessionStateSnapshottedEvent source, ProjectionExecutionContext execution)
    {
        ArgumentNullException.ThrowIfNull(source);
        // Do not synthesize an ITI identity from an accepted session decision or start a
        // second financial workflow. Existing position-monitor/recovery owners remain separate.
        return Task.CompletedTask;
    }
}
