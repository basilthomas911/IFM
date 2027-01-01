using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using static TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailySnapshotEconomicRules;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
public sealed partial class EsDailyRuntimeWorkflow
{
 EsDailyRuntimeDecision?[] Select(EsDailyRuntimeGroup group,EsDailyRuntimeBusinessContext[] contexts,List<EsDailyRuntimeDecision>[] prior,CancellationToken token)
 {
  if(group.Routing?.Purpose==TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyRoutePurpose.ManageExisting)
  {
   var management=new EsDailyRuntimeDecision?[4];
   foreach(var handle in group.Snapshots)
   {
    var i=(int)handle.Strategy;if(!Positive(prior[i]))continue;var at=now();var f=handle.Facts.WaveFinancialInput;
    management[i]=new(){Snapshot=handle,Operator=EsDailyOperator.TradeSelection,BusinessDecision=EsDailyBusinessDecision.NotEligible,ReasonCode="TS.MANAGE_EXISTING_NO_ACTION",
     Explanation=$"No Trade. {handle.Strategy} owns {f?.SignedQuantity} {f?.Contract}; this event proposes no additional workflow-owned management action. New entries are blocked while the position remains open; its financial owner continues stops, reductions and mandatory flatten.",
     Previous=prior[i].ToImmutableArray(),StartedNs=at,FinishedNs=at,EvaluatedNs=at,ClockDomain=physicalClockDomain};
   }
   return management;
  }
  var indices=group.Snapshots.Select(h=>(int)h.Strategy).ToArray();var assessments=ImmutableArray.CreateBuilder<EsDailyRuntimeParticipation>(indices.Length);var economic=new EsDailyEconomicAssessment?[4];var opportunities=new EsDailyRuntimeOpportunityKey?[4];var eligible=ImmutableArray.CreateBuilder<EsDailyStrategyCode>();var unknown=ImmutableArray.CreateBuilder<EsDailyStrategyCode>();var started=new long[4];
  foreach(var i in indices){
   token.ThrowIfCancellationRequested();var context=contexts[i];context.ClearChecks();started[i]=now();var upstream=Positive(prior[i]);
   if(upstream)economic[i]=EsDailySnapshotEconomicRules.AssessCore(context.Snapshot.Facts,context);
   var decisive=prior[i].FirstOrDefault(r=>r.ExecutionStatus==EsDailyExecutionStatus.Evaluated&&r.BusinessDecision is EsDailyBusinessDecision.NotApplicable or EsDailyBusinessDecision.NotEligible);
   var participation=decisive is not null?(decisive.ReasonCode=="RD.TARGET_DISABLED"?EsDailyParticipation.ExcludedKnownDisabled:decisive.BusinessDecision==EsDailyBusinessDecision.NotApplicable?EsDailyParticipation.ExcludedKnownNotApplicable:EsDailyParticipation.ExcludedKnownNoCandidate):upstream&&economic[i]?.Candidate==true?EsDailyParticipation.EligibleCandidate:upstream&&economic[i]?.Candidate==false?EsDailyParticipation.ExcludedKnownNoCandidate:EsDailyParticipation.PotentialContenderUnknown;
   var reason=decisive?.ReasonCode??economic[i]?.ReasonCode??"TS.UPSTREAM_UNAVAILABLE";var text=decisive?.Explanation??economic[i]?.Explanation??"An actual upstream result leaves this target's participation unknown.";
   var checks=ImmutableArray.CreateBuilder<EsDailyRuntimeCheck>();foreach(var earlier in prior[i])checks.AddRange(earlier.Checks);if(economic[i] is{} assessment&&!assessment.Checks.IsDefault)checks.AddRange(context.Checks(assessment.Checks));
   assessments.Add(new(context.Snapshot,participation,reason,text,checks.ToImmutable(),prior[i].ToImmutableArray(),decisive,context.NativeEntry));
   if(participation==EsDailyParticipation.EligibleCandidate)eligible.Add(context.Snapshot.Strategy);if(participation==EsDailyParticipation.PotentialContenderUnknown)unknown.Add(context.Snapshot.Strategy);
   // Closed/unknown peers contribute only their already-recorded participation facts.
   // They cannot create or consume an opportunity after their workflow has stopped.
   opportunities[i]=upstream?Opportunity(context):null;
  }
  var conflict=ContextConflict(group);var eligibleSet=eligible.ToImmutable();var unknownSet=unknown.ToImmutable();
  var outcome=conflict?"ES_DAILY.GROUP_CONTEXT_CONFLICT":unknownSet.Length>0?"ES_DAILY.SELECTION_GROUP_UNAVAILABLE":eligibleSet.Length>1?"ES_DAILY.SIMULTANEOUS_CONFLICT":eligibleSet.Length==0?"ES_DAILY.NO_CANDIDATE":"ES_DAILY.SOLE_CANDIDATE";
  EsDailyStrategyCode? proposed=outcome=="ES_DAILY.SOLE_CANDIDATE"?eligibleSet[0]:null;ImmutableArray<EsDailyStrategyCode> selected=[];var consumption=ImmutableArray.CreateBuilder<EsDailyRuntimeConsumption>();
  foreach(var i in indices)if(economic[i]?.Disposition is EsDailyOpportunityDisposition.ExcludedClosed or EsDailyOpportunityDisposition.MissedClosed&&opportunities[i] is{} closed)consumption.Add(Mark(closed,"Closed",group.Trigger));
  if(proposed is{} winner){var key=opportunities[(int)winner];if(key is null)outcome="ES_DAILY.OPPORTUNITY_CONTEXT_UNAVAILABLE";else{var claim=Mark(key.Value,"Consumed",group.Trigger);consumption.Add(claim);if(claim.Disposition=="Consumed")selected=[winner];else outcome=claim.Disposition=="CapacityUnavailable"?"ES_DAILY.CLAIM_CAPACITY_UNAVAILABLE":"ES_DAILY.OPPORTUNITY_CONSUMED";}}
  else foreach(var target in eligibleSet)if(opportunities[(int)target] is{} key)consumption.Add(Mark(key,"Closed",group.Trigger));
  var evidence=new EsDailyRuntimeSelectionGroup(group,assessments.MoveToImmutable(),eligibleSet,unknownSet,proposed,consumption.ToImmutable(),selected,outcome,checked(started[indices[0]]+5_000_000_000L));var decisions=new EsDailyRuntimeDecision?[4];
  foreach(var i in indices){
   if(!Positive(prior[i]))continue;
   var isSelected=selected.Contains((EsDailyStrategyCode)i);var unavailable=outcome is "ES_DAILY.SELECTION_GROUP_UNAVAILABLE" or "ES_DAILY.GROUP_CONTEXT_CONFLICT" or "ES_DAILY.OPPORTUNITY_CONTEXT_UNAVAILABLE" or "ES_DAILY.CLAIM_CAPACITY_UNAVAILABLE";
   var decision=isSelected?EsDailyBusinessDecision.Selected:economic[i]?.Candidate is null||unavailable?EsDailyBusinessDecision.InputUnavailable:EsDailyBusinessDecision.NotEligible;
   var reason=economic[i]?.Candidate==false?economic[i]!.ReasonCode:outcome;
   var claim=string.Join(", ",consumption.Where(c=>c.Strategy==contexts[i].Snapshot.Strategy).Select(c=>c.Disposition));
   var text=economic[i]?.Candidate==false?economic[i]!.Explanation:EsDailyDecisionExplanation.Selection(contexts[i].Snapshot.Facts,outcome,isSelected,eligibleSet,unknownSet,string.IsNullOrEmpty(claim)?"NotAttempted":claim,contexts[i].NativeEntry?.Ordinal,contexts[i].NativeEntry?.Price);
   var checks=ImmutableArray.CreateBuilder<EsDailyRuntimeCheck>();checks.Add(new(reason,"Performed",text,outcome,"SoleCandidateAndActualOneShotClaim",[]));long? validity=null;var validChecks=prior[i][1].Checks.Where(c=>c.RuleCode==EsDailyOperatorValidityCodec.CheckCode).ToArray();if(validChecks.Length==1){checks.Add(validChecks[0]);if(validChecks[0].Actual is EsDailyRuntimeValidity value)validity=value.ValidUntilNs;}
   var finished=now();decisions[i]=new(){Snapshot=contexts[i].Snapshot,Operator=EsDailyOperator.TradeSelection,BusinessDecision=decision,ReasonCode=reason,Explanation=text,Checks=checks.ToImmutable(),Previous=prior[i].ToImmutableArray(),Payload=new EsDailyRuntimeSelectionPayload("RejectSimultaneous.v1",isSelected,isSelected,validity,contexts[i].NativeEntry,outcome,evidence),ClockDomain=physicalClockDomain,StartedNs=started[i],FinishedNs=finished,EvaluatedNs=finished,EvaluatorVersion="EsDailySnapshotSelectionCoordinator.v1"};
  }
  return decisions;
 }
 static bool Positive(IReadOnlyList<EsDailyRuntimeDecision> prior)=>prior.Count==2&&prior[0].ExecutionStatus==EsDailyExecutionStatus.Evaluated&&prior[0].BusinessDecision==EsDailyBusinessDecision.Eligible&&prior[1].ExecutionStatus==EsDailyExecutionStatus.Evaluated&&prior[1].BusinessDecision==EsDailyBusinessDecision.Eligible;
}

