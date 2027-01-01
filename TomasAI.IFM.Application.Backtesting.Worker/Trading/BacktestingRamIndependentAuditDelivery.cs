// Reuses the qualified financial root's actual snapshot projection descriptors and completion checks.
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventSourcing;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
/// <summary>Actual framework audit descriptors without a NATS actor or financial descriptor; source already committed.</summary>
public sealed record BacktestingRamAuditProjectionCompletion(Guid EventIdentity,string Stream,string PayloadSha256,long SourceEventLogId,long SourceRevision,string DescriptorOutcome);
public sealed class BacktestingRamIndependentAuditDelivery:IEsDailyCommittedAuditDelivery
{
 BacktestingRamAuditProjectionCompletion? lastCompletion;
 public BacktestingRamAuditProjectionCompletion? LastCompletion=>Volatile.Read(ref lastCompletion);
 public EsDailyAuditAppendReceipt ConfirmKnownProjection(EsDailyAuditEvent source,EsDailyAuditAppendReceipt append)=>ConfirmKnownProjection(source,append,LastCompletion);
 internal static EsDailyAuditAppendReceipt ConfirmKnownProjection(EsDailyAuditEvent source,EsDailyAuditAppendReceipt append,BacktestingRamAuditProjectionCompletion? completion)
 {
  if(append.Committed==true&&append.DeliveryAttempted&&append.FailureCategory is null&&completion is{} c&&c.EventIdentity==source.Id&&c.Stream==source.AggregateId&&c.PayloadSha256==source.PayloadSha256&&c.SourceEventLogId>0&&c.SourceRevision>0&&(source.EventId<=0||c.SourceEventLogId==source.EventId)&&c.DescriptorOutcome=="DescriptorAppliedOrIdempotentlyVerified")return append with{ProjectionDeliveryAccepted=true};
  return append;
 }
 readonly IReadOnlyCollection<EventProjectionDescriptor> descriptors;readonly EsDailyCommittedAuditReader originals;readonly IPostgresEventTransaction transactions;
 public BacktestingRamIndependentAuditDelivery(IPostgresEventTransaction transactions,IEventSourceActorDbReadContext committedSource,EsDailyCanonicalLimits limits,string schema="trade")
 {
  this.transactions=transactions;originals=new(committedSource);descriptors=EsDailySnapshotAuditProjectionDescriptors.Create(transactions,limits,schema,originals.RevisionAsync,originals);
 }
 public async ValueTask PublishAsync(DomainEventCollection committed,CancellationToken token=default)
 {
  foreach(var value in committed){if(value is not EsDailyAuditEvent audit)throw new InvalidDataException("SNAPSHOT.AUDIT.NON_AUDIT_SOURCE_REFUSED");
   var revision=await originals.RevisionAsync(audit,token);
   var streamId=Convert.ToInt64(await transactions.ExecuteReadOnlySnapshotAsync((tx,ct)=>tx.ScalarAsync("SELECT eventstreamid FROM event_stream_id WHERE eventstream=$1",[audit.AggregateId],ct),token));
   if(streamId<=0)throw new InvalidDataException("SNAPSHOT.AUDIT.COMMITTED_STREAM_ID_ABSENT");
   var descriptor=descriptors.Single(d=>d.SourceEventType==audit.GetType());
   var context=new ProjectionExecutionContext("EsDailySnapshot.InProcessAudit.v1",audit.EventId,streamId,new("EsDailySnapshot.InProcessAudit.v1",audit.EventId,EventProjectorEffectKind.TargetProjection),Guid.NewGuid(),EventProjectionIdempotencyStrategy.NaturalKeyMutation,token,revision);
   await descriptor.ApplyAsync(audit,context).ConfigureAwait(false);
   Volatile.Write(ref lastCompletion,new(audit.Id,audit.AggregateId,audit.PayloadSha256,audit.EventId,revision,"DescriptorAppliedOrIdempotentlyVerified"));
  }
 }
}
