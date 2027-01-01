using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
public sealed partial class EsDailyRuntimeWorkflow
{
 EsDailyRuntimeDecision EvaluateStage(EsDailyRuntimeBusinessContext context,EsDailyOperator stage,IReadOnlyList<EsDailyRuntimeDecision> prior)
 {
  context.ClearChecks();var started=now();EsDailyStageAssessment assessment;var status=EsDailyExecutionStatus.Evaluated;string? incident=null;
  try{
   var previous=prior.Count==0?null:prior[^1];
   if(stage!=EsDailyOperator.RegimeDiscovery&&previous is not{ExecutionStatus:EsDailyExecutionStatus.Evaluated,BusinessDecision:EsDailyBusinessDecision.Eligible or EsDailyBusinessDecision.Selected or EsDailyBusinessDecision.Composed or EsDailyBusinessDecision.RiskApproved})
    assessment=EsDailySnapshotStages.Decision(EsDailyBusinessDecision.BlockedByUpstream,"PIPELINE.UPSTREAM_BLOCKED","The actual "+previous!.Operator+" result "+previous.ReasonCode+" did not satisfy this stage's dependency.");
   else assessment=stage switch{EsDailyOperator.RegimeDiscovery=>context.Snapshot.Group.Routing is {IsSelected:true} route?EsDailySnapshotStages.Decision(EsDailyBusinessDecision.Eligible,"RD.ROUTER_SELECTED",route.Description):EsDailySnapshotStages.RegimeCore(context.Snapshot.Facts,context),EsDailyOperator.MarketCondition=>market.AssessCore(context.Snapshot.Facts,context),EsDailyOperator.OrderComposition=>composition.AssessCore(context.Snapshot.Facts,null,context),EsDailyOperator.RiskManagement=>risk.AssessCore(context.Snapshot.Facts,null,context),_=>throw new InvalidOperationException("Selection is resolved once for the complete group.")};
  }catch(OperationCanceledException){throw;}catch(Exception error){assessment=EsDailySnapshotStages.Decision(EsDailyBusinessDecision.NoDecision,"PIPELINE.TECHNICAL_FAILURE",error.GetType().Name+": "+error.Message);status=EsDailyExecutionStatus.Failed;incident="EvaluatorFailure";}
  return new(){Snapshot=context.Snapshot,Operator=stage,ExecutionStatus=status,BusinessDecision=assessment.Decision,ReasonCode=assessment.ReasonCode,Explanation=assessment.Explanation,Checks=context.Checks(assessment.Checks),Previous=prior.ToImmutableArray(),Payload=stage==EsDailyOperator.OrderComposition?context.Candidate:stage==EsDailyOperator.RiskManagement?context.Risk:null,ClockDomain=physicalClockDomain,StartedNs=started,FinishedNs=now(),EvaluatedNs=now(),EvaluatorVersion="EsDailySnapshotWorkflow.v1",IncidentCategory=incident};
 }

 EsDailyRuntimeDecision ManagementNoAction(EsDailyRuntimeBusinessContext context,IReadOnlyList<EsDailyRuntimeDecision> prior)
 {
  var at=now();var f=context.Snapshot.Facts.WaveFinancialInput;
  return new(){Snapshot=context.Snapshot,Operator=EsDailyOperator.MarketCondition,BusinessDecision=EsDailyBusinessDecision.Eligible,
   ReasonCode="MC.EXISTING_POSITION_OBSERVATION",Explanation=$"Existing {context.Snapshot.Strategy} position, quantity {f?.SignedQuantity}, is being observed. No workflow-owned order action is proposed, so entry-only market readiness is not evaluated; independent financial protection remains active.",
   Previous=prior.ToImmutableArray(),StartedNs=at,FinishedNs=at,EvaluatedNs=at,ClockDomain=physicalClockDomain};
 }
 static long Reserve(EsDailyRuntimeGroup group,ImmutableArray<EsDailyRuntimeDecision> decisions)
 {
  // Explicit conservative typed-node reservation, not serialized bytes or exact managed heap size.
  long bytes=4096L+group.Snapshots.Length*4096L+decisions.Length*512L;
  foreach(var d in decisions){
   bytes=checked(bytes+2L*(d.ReasonCode.Length+d.Explanation.Length+d.EvaluatorVersion.Length)+d.Previous.Length*8L);
   foreach(var check in d.Checks){bytes=checked(bytes+768+2L*(check.RuleCode.Length+check.State.Length+check.Explanation.Length));if(check.Actual is string a)bytes=checked(bytes+2L*a.Length);if(check.Required is string r)bytes=checked(bytes+2L*r.Length);foreach(var missing in check.MissingFields)bytes=checked(bytes+2L*missing.Length+24);}
   var payloadBytes=d.Payload switch{null=>0,EsDailyRuntimeSelectionPayload=>4096,EsDailyRuntimeCandidate=>2048,EsDailyRuntimeRiskProposal p=>8192+(p.Sizing.Requirements?.Exposures.Length??0)*128,_=>throw new InvalidOperationException("Unknown runtime payload reservation.")};bytes=checked(bytes+payloadBytes);
  }
  return bytes;
 }
}
