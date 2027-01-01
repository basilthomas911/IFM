using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Ifm.SnapshotFinancialCausality;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed partial class FinancialRootFacade
{
 FinancialTypedSnapshotBridge? typedFinancialBridge;
 ImmutableArray<EsDailySnapshotAuxiliaryPublication> typedConfigurationPublications;
 public async Task<FinancialSnapshotGroupDispatch> CaptureAndEvaluatePreparedInMemoryGroupAsync(
  EsDailySnapshotCaptureTrigger trigger,EsDailySnapshotSourceView? sourceView,
  ImmutableArray<EsDailySnapshotAuxiliaryPublication> preparedAuxiliaries,string sourceClassification,string invocationId,CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.DispatchEstablished,token).ConfigureAwait(false);
  await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);
  if(paper?.Ready!=true||!monitorStarted||actors?.IsReady!=true||orderObservations is null||accountObservations?.IsHealthy!=true)
   throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_PAPER_BROKER_AND_MONITOR_REQUIRED");
  if(preparedInMemoryPolicies?.Length!=4||sourceClassification!=InMemorySourceClassification||trigger.Namespace!=actualSnapshotNamespace||
   trigger.EvaluationScopeId!=invocation.Subject.RunId.ToString("D")||trigger.KnowledgeCutNs!=clock.GetTimestamp()||preparedAuxiliaries.Length>64)
   throw new InvalidDataException("FINANCIAL.MEMORY.EXACT_PREPARED_CAPTURE_SCOPE_REQUIRED");
  if(!snapshotGroupAdmission.Wait(0))throw new InvalidOperationException("FINANCIAL.ROOT.GROUP_BUSY_NO_ENTRY_QUEUE");
  var audit=provider.GetRequiredService<FinancialCausalAuditSink>();
  try{
   var causal=provider.GetRequiredService<FinancialCausalWorkRegistry>();var frame=causal.RequireCurrentRootFrame(clock,owner);
   await FinancialPreparedAuditBoundary.BeforeGroupAsync(audit.DrainCurrentFrameAsync,token).ConfigureAwait(false);
   var date=RequireActualConfigurationDeployment().Request.SessionId.Date;
   var financial=await ExportActualFinancialAuthorityAsync(trigger.Namespace,trigger.EvaluationScopeId,date,clock.GetTimestamp(),token).ConfigureAwait(false);
   var actual=financial.Publication??EsDailySnapshotFinancialProjection.Missing(new(trigger.Namespace,trigger.EvaluationScopeId,invocation.Subject.Contract,date),financial.LogicalUtcKnowledgeCutNs);
   var inputs=FinancialPreparedSnapshotCapture.Prepare(trigger,sourceView,preparedAuxiliaries,[],actual);
   if(typedConfigurationPublications.IsDefault){
    var configurations=provider.GetRequiredService<EsDailySnapshotPreparationMemory>().ReadRetained(invocation.Subject.Contract,date,financial.LogicalUtcKnowledgeCutNs);
    var initial=FinancialPreparedSnapshotCapture.Prepare(trigger,null,[],configurations,actual);
    typedConfigurationPublications=initial.Publications.Take(initial.Publications.Count-1).ToImmutableArray();
   }
   inputs=inputs with{Publications=inputs.Publications.Take(inputs.Publications.Count-1).Concat(typedConfigurationPublications).Append(actual).ToArray()};
   var physical=provider.GetRequiredService<IEsDailySnapshotPhysicalClock>();
   typedFinancialBridge??=new(physical.PhysicalNowNs,physicalClockDomain:physical.PhysicalClockDomain);
   var evaluated=typedFinancialBridge.Evaluate(trigger,inputs,provider.GetRequiredService<EsDailyCanonicalLimits>(),token);
   var wire=evaluated.Wire;
   audit.BeginObservation(wire.Snapshots);
   try{
    foreach(var snapshot in wire.Snapshots)await audit.RecordSnapshotAsync(snapshot,token).ConfigureAwait(false);
    foreach(var decision in wire.Decisions){var snapshot=wire.Snapshots.Single(s=>s.Identity==decision.Identity);await audit.RecordAsync(snapshot,decision,token).ConfigureAwait(false);}
   }catch{typedFinancialBridge.NoteAuditFailure();throw;}
   var observed=audit.CompleteObservation();
   var auditDrainPerformed=await FinancialTypedAuditHandoffBoundary.DrainBeforeHandoffAsync(wire.Decisions,
    audit.DrainCurrentFrameAsync,typedFinancialBridge.NoteAuditFailure,token).ConfigureAwait(false);
   var handoff=provider.GetRequiredService<IEsDailySnapshotPostDecisionHandoff>();
   foreach(var snapshot in wire.Snapshots){var decisions=wire.Decisions.Where(d=>d.Identity==snapshot.Identity).ToImmutableArray();
    if(FinancialTypedAuditHandoffBoundary.RequiresHandoff(decisions.Single(d=>d.Operator==EsDailyOperator.RiskManagement)))
     await handoff.DispatchAsync(snapshot,decisions,token).ConfigureAwait(false);
   }
   var measured=new FinancialInMemoryDispatchReceipt(wire.Snapshots.Select(s=>new SnapshotTargetInvocation(s.Identity.EvaluationId,"TypedSharedWorkflowCompleted")).ToImmutableArray(),evaluated.CalculationElapsed,evaluated.CalculationAllocatedBytes);
   await WriteActualWorkflowObservationAsync(frame,invocationId,typedFinancialBridge,audit,observed,measured,token,auditDrainPerformed).ConfigureAwait(false);
   if(causal.RequireCurrentRootFrame(clock,owner)!=frame)throw new InvalidDataException("FINANCIAL.ROOT.SUBMISSION_FRAME_CHANGED");
   return new(frame,wire.Snapshots[0].Identity.GroupId,measured.Targets){SharedDispatchMeasurement=measured};
  }finally{audit.AbandonObservation();snapshotGroupAdmission.Release();}
 }
}
