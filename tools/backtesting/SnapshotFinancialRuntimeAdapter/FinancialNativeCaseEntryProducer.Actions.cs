using System.Collections.Immutable;
using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialRuntimeAdapter;
public sealed partial class FinancialNativeCaseEntryProducer
{
 readonly HashSet<Guid> attemptedActions=[];FinancialRootFrameLease? retainedFailedActionLease;
 /// <summary>Data-authored explicit case actions at the ACTUAL acknowledged source cut.
 /// Each gets its own causal root. No native event, raw input or strategy replay is invented.</summary>
 public async Task<ImmutableArray<FinancialSnapshotGroupDispatch>> ExecuteExplicitActionsAfterAcknowledgementAsync(CancellationToken token)
 {
  if(!await serial.WaitAsync(0,token).ConfigureAwait(false))throw new InvalidOperationException("FINANCIAL.ENTRY.BUSY_NO_ENTRY_QUEUE");
  try
  {
   if(sealedEntries||failed)throw new InvalidOperationException("FINANCIAL.ENTRY.PERMANENTLY_CLOSED");
   var cut=ReadActualAcknowledgedCut()??throw new InvalidOperationException("FINANCIAL.ENTRY.ACTUAL_ACKED_PREFIX_REQUIRED");
   var ack=sources.ObservedEpoch.Acknowledged.Last();
   if(ack.AvailableNs!=clock.GetTimestamp())throw new InvalidDataException("FINANCIAL.ENTRY.ACTUAL_ACKED_SOURCE_TIME_REQUIRED");
   var actions=plan.AtActuallyAppliedSource(cut.LastSourceOrdinal,ack.AvailableNs);
   var dispatches=ImmutableArray.CreateBuilder<FinancialSnapshotGroupDispatch>();
   foreach(var action in actions)
   {
    if(WorkerEpochProtocolScope.Current is not IFinancialOwnedWorkerControl control||control.RunId!=envelope.Subject.RunId||control.Generation!=envelope.Subject.ControlGeneration)
     throw new InvalidOperationException("FINANCIAL.ENTRY.ACTUAL_ORIGINAL_CONTROL_REQUIRED");
    await control.RequireAsync(WorkerEpochEffect.AdmitFrame,token).ConfigureAwait(false);
    if(!attemptedActions.Add(action.Source.ActionId))throw new InvalidOperationException("FINANCIAL.ENTRY.CASE_ACTION_ALREADY_ATTEMPTED_NO_REPLAY");
    var frame=causal.BeginFrame(checked(causal.ReadQuiescentFrameSequence()+1));
    using(causal.EnterRoot(frame))
    {
     var lease=await root.BindActualFinancialFrameAsync(token).ConfigureAwait(false);
     try
     {
      if(lastObservedRaw!=(long)ack.OriginalRawOrdinal||lastActualSourceFrameId==Guid.Empty)throw new InvalidDataException("FINANCIAL.ENTRY.ACTUAL_OBSERVED_SOURCE_FRAME_REQUIRED");
      var first=action.Snapshots[0];var session=DateOnly.ParseExact(first.InstrumentSession.Value!.ValueDate.Value!,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
      var actualFinancial=await root.ExportActualFinancialAuthorityAsync(first.Identity.Namespace,first.Identity.EvaluationScopeId,session,action.Source.SourceAvailableNs,token).ConfigureAwait(false);
      var financial=new FinancialActualFinancialExport(1,"FinancialActualFinancialExport.v1",envelope.Subject,action.Source.ActionId,actualFinancial.OriginalKnowledgeCutNs,actualFinancial.LogicalUtcKnowledgeCutNs,actualFinancial.Publisher,actualFinancial.Publication);
      var captured=await materializer.CaptureInMemoryAsync(action,ack,lastActualSourceFrameId,financial,token).ConfigureAwait(false);
      var bound=control.BindActualActionInputs(captured);
      if(bound.ActionId!=action.Source.ActionId||bound.OriginStatus!=captured.Origin.Status)throw new InvalidDataException("FINANCIAL.ENTRY.ACTUAL_ACTION_BINDING_RECEIPT_REQUIRED");
      var dispatch=await root.EvaluateSnapshotGroupAsync(captured.Snapshots,mapping,"ExplicitSnapshotCaseAction/"+action.Source.ActionId.ToString("N"),token).ConfigureAwait(false);
      FinancialSnapshotDispatchCompletion.Require(dispatch,frame.FrameId,action.Source.GroupId,captured.Snapshots);
      await lease.DrainAndReleaseAsync(token).ConfigureAwait(false);await causal.CompleteCurrentFrameAsync(token).ConfigureAwait(false);
      lock(completed){if(completed.Count>=plan.Actions.Length)throw new InvalidDataException("FINANCIAL.ENTRY.DISPATCH_RETENTION_BOUND");completed.Add(dispatch);}
      dispatches.Add(dispatch);lastBoundaryKind="ExplicitSnapshotCaseActionBoundary";
     }
     catch{retainedFailedActionLease=lease;throw;}
    }
   }
   return dispatches.ToImmutable();
  }
  catch{failed=true;throw;}
  finally{serial.Release();}
 }
}
