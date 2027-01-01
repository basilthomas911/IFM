using System.Collections.Immutable;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using Ifm.SnapshotFinancialCausality;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed record FinancialSnapshotGroupDispatch(Guid ActualFrameId,string GroupId,ImmutableArray<SnapshotTargetInvocation> Targets)
 {public FinancialSnapshotAuditEvidence? ActualAuditDrain{get;init;} public FinancialInMemoryDispatchReceipt? SharedDispatchMeasurement{get;init;}}
public sealed partial class FinancialRootFacade
{
 readonly SemaphoreSlim snapshotGroupAdmission=new(1,1);
 public async Task<FinancialSnapshotGroupDispatch> EvaluateSnapshotGroupAsync(ImmutableArray<EsDailyStrategySnapshot> snapshots,
  EsDailyClockMapping mapping,string invocationId,CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.DispatchEstablished,token).ConfigureAwait(false);
  if(paper?.Ready!=true||!monitorStarted||actors?.IsReady!=true||orderObservations is null||accountObservations?.IsHealthy!=true)
   throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_PAPER_BROKER_AND_MONITOR_REQUIRED");
  var causal=provider.GetRequiredService<IReplayCausalMessageTracker>() as FinancialCausalWorkRegistry
   ??throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_FINANCIAL_CAUSAL_TRACKER_REQUIRED");
  var frame=causal.RequireCurrentRootFrame(clock,owner);
  if(snapshots.Length!=4||!snapshots.Select(s=>s.Identity.StrategyCode).Order().SequenceEqual(Enum.GetValues<EsDailyStrategyCode>().Order())||
   snapshots.Select(s=>(s.Identity.Namespace,s.Identity.EvaluationScopeId,s.Identity.OriginalTriggerId,s.Identity.GroupId)).Distinct().Count()!=1)
   throw new InvalidDataException("FINANCIAL.ROOT.EXACT_FOUR_TARGET_GROUP_REQUIRED");
  if(!snapshotGroupAdmission.Wait(0))throw new InvalidOperationException("FINANCIAL.ROOT.GROUP_BUSY_NO_ENTRY_QUEUE");
  try{
   var limits=provider.GetRequiredService<EsDailyCanonicalLimits>();
   var consumer=provider.GetRequiredService<IEsDailySnapshotCommandConsumer>();
   var observedAudit=provider.GetRequiredService<FinancialCausalAuditSink>();
   // Bound outstanding audit facts to one complete group; the previous group is
   // drained before admitting another, including multiple ITIs on one raw row.
   await FinancialPreparedAuditBoundary.BeforeGroupAsync(observedAudit.DrainCurrentFrameAsync,token).ConfigureAwait(false);
   observedAudit.BeginObservation(snapshots);
   var measured=await FinancialInMemoryGroupDispatch.EvaluateAsync(snapshots,mapping,invocationId,limits,consumer,token).ConfigureAwait(false);
   var observed=observedAudit.CompleteObservation();
   await WriteActualWorkflowObservationAsync(frame,invocationId,consumer,observedAudit,observed,measured,token).ConfigureAwait(false);
   var completed=measured.Targets;
   // Audit owns an independent bounded writer lifetime and SQL permit.
   if(causal.RequireCurrentRootFrame(clock,owner)!=frame)throw new InvalidDataException("FINANCIAL.ROOT.SUBMISSION_FRAME_CHANGED");
   return new(frame,snapshots[0].Identity.GroupId,completed){SharedDispatchMeasurement=measured};
  }finally{provider.GetRequiredService<FinancialCausalAuditSink>().AbandonObservation();snapshotGroupAdmission.Release();}
 }
}
