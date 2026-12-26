using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public interface IEsDailySnapshotFiniteTimerLease:IDisposable
{
    TimeProvider Clock{get;}IReplayBusinessScheduler Scheduler{get;}string ClockDomain{get;}
    int MaximumRegistrations{get;}int MaximumCallbacksPerAdvance{get;}void RequireCurrent();
}
public sealed partial class EsDailyPaperOwner
{
    int snapshotMonitorInstalled;
    internal sealed record SnapshotProtectionScope(EsDailySessionEntityId Session,Guid GrantId,Guid OwnerGeneration,long BrokerOwnerEpoch,EsDailySnapshotReplaySourceBinding Source);
    internal SnapshotProtectionScope? SnapshotProtection(IEsDailySnapshotFiniteTimerLease timer)
    {
        var active=running;
        return active is not null&&replay?.SnapshotSource is{} source&&source.Session==active.Id&&Ready&&Volatile.Read(ref snapshotMonitorInstalled)==1&&
            ReferenceEquals(clock,timer.Clock)&&ReferenceEquals(replay.Scheduler,timer.Scheduler)
            ?new(active.Id,active.Grant.GrantId,active.Grant.OwnerGeneration,active.Session.OwnerEpoch,source):null;
    }
    internal void RequireSnapshotProtection(SnapshotProtectionScope scope,IEsDailySnapshotFiniteTimerLease timer)
    {timer.RequireCurrent();if(SnapshotProtection(timer)!=scope)throw new InvalidOperationException("ES_DAILY.SNAPSHOT_PROTECTION.PAPER_OWNER_CHANGED_OR_MONITOR_NOT_INSTALLED");}
}
/// <summary>Actual initialized paper owner plus its registered logical monitor. No host is started by acquisition.</summary>
public sealed class PaperEsDailySnapshotProtectionOwner(EsDailyPaperOwner paper,EsDailySessionEntityId sourceSession,Guid sourceJournalEpoch,
    Func<CancellationToken,ValueTask<IEsDailySnapshotFiniteTimerLease?>> acquireTimer):IEsDailySnapshotProtectionOwner
{
    public async ValueTask<IEsDailySnapshotProtectionOwnerLease?> AcquireAsync(EsDailySnapshotRiskInputEnvelope input,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();var timer=await acquireTimer(token).ConfigureAwait(false);if(timer is null)return null;
        try
        {
            timer.RequireCurrent();var scope=paper.SnapshotProtection(timer);if(scope is null)return null;
            paper.RequireSnapshotProtection(scope,timer);if(sourceSession!=scope.Session||sourceJournalEpoch==Guid.Empty||scope.Source.JournalEpoch!=sourceJournalEpoch)return null;
            var result=new Lease(paper,scope,timer,sourceJournalEpoch);timer=null;return result;
        }
        finally{timer?.Dispose();}
    }
    sealed class Lease(EsDailyPaperOwner paper,EsDailyPaperOwner.SnapshotProtectionScope scope,IEsDailySnapshotFiniteTimerLease timer,Guid journalEpoch):IEsDailySnapshotProtectionOwnerLease
    {
        bool disposed;public EsDailySessionEntityId Session=>scope.Session;public EsDailySessionEntityId FinancialSession=>scope.Session;
        public Guid JournalEpoch=>journalEpoch;public Guid GrantId=>scope.GrantId;public Guid FinancialOwnerGeneration=>scope.OwnerGeneration;
        public string ClockDomain=>timer.ClockDomain;public int MaximumTimerRegistrations=>timer.MaximumRegistrations;public int MaximumCallbacksPerAdvance=>timer.MaximumCallbacksPerAdvance;
        public TomasAI.IFM.Application.Storage.EventSourceDb.EsDailyJournalReadLimits? JournalReadLimits=>scope.Source.Limits;
        public void RequireCurrent(){ObjectDisposedException.ThrowIf(disposed,this);paper.RequireSnapshotProtection(scope,timer);}
        public void Dispose(){if(disposed)return;disposed=true;timer.Dispose();}
    }
}
