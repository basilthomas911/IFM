using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Shared.Time;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed partial class EsDailyPaperOwner
{
    /// <summary>Starts the normal financial grant/session for the explicit isolated snapshot
    /// route. No legacy Accepted decision or trade approval is supplied. Source publication,
    /// broker-flat, authority, capacity, grant and assignment checks remain in the shared body.</summary>
    public Task<bool> EnsureSnapshotAsync(AssignedEsDailyPublicationBundle bundle,EsDailySessionEntityId id,
        DateTime open,DateTime flatten,CancellationToken token)
    {
        var calendar=services.GetRequiredService<IMarketSessionCalendar>();
        var published=bundle.Children.Select(x=>x.Parameters).OfType<EsDailyStrategyParameterValue>().Select(x=>x.Value);
        if(flatten!=EsDailySessionCoordinator.FlattenAt(calendar,id.Date,published))
            throw new InvalidDataException("ES_DAILY.SNAPSHOT_BOOTSTRAP.PUBLISHED_FLATTEN_MISMATCH");
        return EnsureCoreAsync(bundle,id,open,flatten,token,null,true);
    }

    void RequireSnapshotBootstrapBinding(EsDailySessionEntityId id)
    {
        if(!environment.IsEnvironment("Backtesting")||replay is null||!ReferenceEquals(replay.Clock,clock)||
            !ReferenceEquals(replay.Scheduler.BusinessClock,clock)||replay.RunId!=id.ScopeId||replay.Plan is null||
            !(replay.RamSource is{} ram&&ram.Identity.Session==id&&ram.Identity.SourceEpoch!=Guid.Empty||replay.SnapshotSource is{} source&&source.Session==id&&source.JournalEpoch!=Guid.Empty)||
            clock is not IMessageFrameClockIdentity {RunId:{} run,Generation:{} generation,ReplayFrameId:{} frame}||
            run!=id.ScopeId||generation==Guid.Empty||frame==Guid.Empty||broker.Environment!=BrokerEnvironment.Emulator||
            broker.AccountAlias!=replay.Account)
            throw new InvalidOperationException("ES_DAILY.SNAPSHOT_BOOTSTRAP.ACTUAL_OWNED_REPLAY_BINDING_REQUIRED");
        if(replay.RamSource is{} selectedRam)selectedRam.RequireHealthy();else replay.SnapshotSource!.Validate();
    }
}
