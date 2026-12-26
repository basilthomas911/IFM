using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventSourcing;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
/// <summary>Actual framework audit descriptors without a NATS actor or financial descriptor; source already committed.</summary>
public sealed class SnapshotInProcessAuditDelivery:IEsDailyCommittedAuditDelivery
{
 readonly IReadOnlyCollection<EventProjectionDescriptor> descriptors;readonly EsDailyCommittedAuditReader originals;readonly AttemptSupervisor owner;readonly SnapshotBoundPostgres transactions;
 public SnapshotInProcessAuditDelivery(SnapshotBoundPostgres transactions,IEventSourceActorDbReadContext committedSource,AttemptSupervisor owner,EsDailyCanonicalLimits limits,string schema="trade")
 {
  this.owner=owner;this.transactions=transactions;originals=new(committedSource);descriptors=EsDailySnapshotAuditProjectionDescriptors.Create(transactions,limits,schema,originals.RevisionAsync,originals);
 }
 public async ValueTask PublishAsync(DomainEventCollection committed,CancellationToken token=default)
 {
  foreach(var value in committed){if(value is not EsDailyAuditEvent audit)throw new InvalidDataException("SNAPSHOT.AUDIT.NON_AUDIT_SOURCE_REFUSED");
   var revision=await owner.RunIoAsync(ct=>originals.RevisionAsync(audit,ct),token);
   var streamId=Convert.ToInt64(await transactions.ExecuteReadOnlySnapshotAsync((tx,ct)=>tx.ScalarAsync("SELECT eventstreamid FROM event_stream_id WHERE eventstream=$1",[audit.AggregateId],ct),token));
   if(streamId<=0)throw new InvalidDataException("SNAPSHOT.AUDIT.COMMITTED_STREAM_ID_ABSENT");
   var descriptor=descriptors.Single(d=>d.SourceEventType==audit.GetType());
   var context=new ProjectionExecutionContext("EsDailySnapshot.InProcessAudit.v1",audit.EventId,streamId,new("EsDailySnapshot.InProcessAudit.v1",audit.EventId,EventProjectorEffectKind.TargetProjection),Guid.NewGuid(),EventProjectionIdempotencyStrategy.NaturalKeyMutation,token,revision);
   await descriptor.ApplyAsync(audit,context).ConfigureAwait(false);
  }
 }
}
