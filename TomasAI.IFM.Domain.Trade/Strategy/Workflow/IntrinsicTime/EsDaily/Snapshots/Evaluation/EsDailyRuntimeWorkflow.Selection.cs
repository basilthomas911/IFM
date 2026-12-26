using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using static TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailySnapshotEconomicRules;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
public sealed partial class EsDailyRuntimeWorkflow
{
 EsDailyRuntimeDecision[] Select(EsDailyRuntimeGroup group,EsDailyRuntimeBusinessContext[] contexts,List<EsDailyRuntimeDecision>[] prior,CancellationToken token)
 {
  var assessments=ImmutableArray.CreateBuilder<EsDailyRuntimeParticipation>(4);var economic=new EsDailyEconomicAssessment?[4];var opportunities=new EsDailyRuntimeOpportunityKey?[4];var eligible=ImmutableArray.CreateBuilder<EsDailyStrategyCode>();var unknown=ImmutableArray.CreateBuilder<EsDailyStrategyCode>();var started=new long[4];
  for(var i=0;i<4;i++){
   token.ThrowIfCancellationRequested();var context=contexts[i];context.ClearChecks();started[i]=now();var upstream=Positive(prior[i]);
   if(upstream)economic[i]=EsDailySnapshotEconomicRules.AssessCore(context.Snapshot.Facts,context);
   var decisive=prior[i].FirstOrDefault(r=>r.ExecutionStatus==EsDailyExecutionStatus.Evaluated&&r.BusinessDecision is EsDailyBusinessDecision.NotApplicable or EsDailyBusinessDecision.NotEligible);
   var participation=decisive is not null?(decisive.ReasonCode=="RD.TARGET_DISABLED"?EsDailyParticipation.ExcludedKnownDisabled:decisive.BusinessDecision==EsDailyBusinessDecision.NotApplicable?EsDailyParticipation.ExcludedKnownNotApplicable:EsDailyParticipation.ExcludedKnownNoCandidate):upstream&&economic[i]?.Candidate==true?EsDailyParticipation.EligibleCandidate:upstream&&economic[i]?.Candidate==false?EsDailyParticipation.ExcludedKnownNoCandidate:EsDailyParticipation.PotentialContenderUnknown;
   var reason=decisive?.ReasonCode??economic[i]?.ReasonCode??"TS.UPSTREAM_UNAVAILABLE";var text=decisive?.Explanation??economic[i]?.Explanation??"An actual upstream result leaves this target's participation unknown.";
   var checks=ImmutableArray.CreateBuilder<EsDailyRuntimeCheck>();foreach(var earlier in prior[i])checks.AddRange(earlier.Checks);if(economic[i] is{} assessment&&!assessment.Checks.IsDefault)checks.AddRange(context.Checks(assessment.Checks));
   assessments.Add(new(context.Snapshot,participation,reason,text,checks.ToImmutable(),prior[i].ToImmutableArray(),decisive,context.NativeEntry));
   if(participation==EsDailyParticipation.EligibleCandidate)eligible.Add(context.Snapshot.Strategy);if(participation==EsDailyParticipation.PotentialContenderUnknown)unknown.Add(context.Snapshot.Strategy);opportunities[i]=Opportunity(context);
  }
  var conflict=ContextConflict(group);var eligibleSet=eligible.ToImmutable();var unknownSet=unknown.ToImmutable();
  var outcome=conflict?"ES_DAILY.GROUP_CONTEXT_CONFLICT":unknownSet.Length>0?"ES_DAILY.SELECTION_GROUP_UNAVAILABLE":eligibleSet.Length>1?"ES_DAILY.SIMULTANEOUS_CONFLICT":eligibleSet.Length==0?"ES_DAILY.NO_CANDIDATE":"ES_DAILY.SOLE_CANDIDATE";
  EsDailyStrategyCode? proposed=outcome=="ES_DAILY.SOLE_CANDIDATE"?eligibleSet[0]:null;ImmutableArray<EsDailyStrategyCode> selected=[];var consumption=ImmutableArray.CreateBuilder<EsDailyRuntimeConsumption>();
  for(var i=0;i<4;i++)if(economic[i]?.Disposition is EsDailyOpportunityDisposition.ExcludedClosed or EsDailyOpportunityDisposition.MissedClosed&&opportunities[i] is{} closed)consumption.Add(Mark(closed,"Closed",group.Trigger));
  if(proposed is{} winner){var key=opportunities[(int)winner];if(key is null)outcome="ES_DAILY.OPPORTUNITY_CONTEXT_UNAVAILABLE";else{var claim=Mark(key.Value,"Consumed",group.Trigger);consumption.Add(claim);if(claim.Disposition=="Consumed")selected=[winner];else outcome=claim.Disposition=="CapacityUnavailable"?"ES_DAILY.CLAIM_CAPACITY_UNAVAILABLE":"ES_DAILY.OPPORTUNITY_CONSUMED";}}
  else foreach(var target in eligibleSet)if(opportunities[(int)target] is{} key)consumption.Add(Mark(key,"Closed",group.Trigger));
  var evidence=new EsDailyRuntimeSelectionGroup(group,assessments.MoveToImmutable(),eligibleSet,unknownSet,proposed,consumption.ToImmutable(),selected,outcome,checked(started[0]+5_000_000_000L));var decisions=new EsDailyRuntimeDecision[4];
  for(var i=0;i<4;i++){
   var upstream=Positive(prior[i]);var isSelected=selected.Contains((EsDailyStrategyCode)i);var unavailable=outcome is "ES_DAILY.SELECTION_GROUP_UNAVAILABLE" or "ES_DAILY.GROUP_CONTEXT_CONFLICT" or "ES_DAILY.OPPORTUNITY_CONTEXT_UNAVAILABLE" or "ES_DAILY.CLAIM_CAPACITY_UNAVAILABLE";
   var decision=!upstream?EsDailyBusinessDecision.BlockedByUpstream:isSelected?EsDailyBusinessDecision.Selected:economic[i]?.Candidate is null||unavailable?EsDailyBusinessDecision.InputUnavailable:EsDailyBusinessDecision.NotEligible;
   var reason=!upstream?"TS.BLOCKED_BY_UPSTREAM":economic[i]?.Candidate==false?economic[i]!.ReasonCode:outcome;
   var text=!upstream?"Selection retained the actual upstream dependency result and submitted its proof-based group participation.":isSelected?"Sole eligible target with no unknown contender; actual volatile opportunity compare-and-mark succeeded.":economic[i]?.Candidate==false?economic[i]!.Explanation:"Group resolution did not select this target: "+outcome;
   var checks=ImmutableArray.CreateBuilder<EsDailyRuntimeCheck>();checks.Add(new(reason,"Performed",text,outcome,"SoleCandidateAndActualOneShotClaim",[]));long? validity=null;var validChecks=prior[i][1].Checks.Where(c=>c.RuleCode==EsDailyOperatorValidityCodec.CheckCode).ToArray();if(validChecks.Length==1){checks.Add(validChecks[0]);if(validChecks[0].Actual is EsDailyRuntimeValidity value)validity=value.ValidUntilNs;}
   var finished=now();decisions[i]=new(){Snapshot=contexts[i].Snapshot,Operator=EsDailyOperator.TradeSelection,BusinessDecision=decision,ReasonCode=reason,Explanation=text,Checks=checks.ToImmutable(),Previous=prior[i].ToImmutableArray(),Payload=new EsDailyRuntimeSelectionPayload("RejectSimultaneous.v1",isSelected,isSelected,validity,contexts[i].NativeEntry,outcome,evidence),ClockDomain=physicalClockDomain,StartedNs=started[i],FinishedNs=finished,EvaluatedNs=finished,EvaluatorVersion="EsDailySnapshotSelectionCoordinator.v1"};
  }
  return decisions;
 }
 static bool Positive(IReadOnlyList<EsDailyRuntimeDecision> prior)=>prior.Count==2&&prior[0].ExecutionStatus==EsDailyExecutionStatus.Evaluated&&prior[0].BusinessDecision==EsDailyBusinessDecision.Eligible&&prior[1].ExecutionStatus==EsDailyExecutionStatus.Evaluated&&prior[1].BusinessDecision==EsDailyBusinessDecision.Eligible;
}

