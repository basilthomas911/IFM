using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Shared.Time;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed partial class EsDailyPaperOwner
{
    /// <summary>Starts the normal financial grant/session for the explicit isolated snapshot
    /// route. No legacy Accepted decision or trade approval is supplied. Source publication,
    /// broker-flat, authority, capacity, grant and assignment checks remain in the shared body.</summary>
    public Task<bool> EnsureSnapshotAsync(AssignedEsDailyPublicationBundle bundle,EsDailySessionEntityId id,
        DateTime open,DateTime flatten,CancellationToken token)
        => EnsureCoreAsync(bundle,id,open,flatten,token,null,true);

    void RequireSnapshotBootstrapBinding(EsDailySessionEntityId id)
    {
        if(!environment.IsEnvironment("Backtesting")||replay is null||!ReferenceEquals(replay.Clock,clock)||
            !ReferenceEquals(replay.Scheduler.BusinessClock,clock)||replay.RunId!=id.ScopeId||replay.Plan is null||
            replay.SnapshotSource is not{} source||source.Session!=id||source.JournalEpoch==Guid.Empty||
            clock is not IMessageFrameClockIdentity {RunId:{} run,Generation:{} generation,ReplayFrameId:{} frame}||
            run!=id.ScopeId||generation==Guid.Empty||frame==Guid.Empty||broker.Environment!=BrokerEnvironment.Emulator||
            broker.AccountAlias!=replay.Account)
            throw new InvalidOperationException("ES_DAILY.SNAPSHOT_BOOTSTRAP.ACTUAL_OWNED_REPLAY_BINDING_REQUIRED");
        source.Validate();
    }
}
