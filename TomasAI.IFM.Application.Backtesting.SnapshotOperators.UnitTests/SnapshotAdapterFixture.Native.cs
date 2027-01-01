using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
internal static partial class SnapshotAdapterFixture
{
 static EsDailyStrategySnapshot Native(EsDailyStrategySnapshot s,EsDailyStrategyCode code)
 {
  var bull=code is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade;var trail=code==EsDailyStrategyCode.MorningBear?40m:code==EsDailyStrategyCode.AfternoonBearExtension?15m:10m;
  var first=new EsDailyEventFact{SourceOrdinal=N(1407,"recordOrdinal"),EventNs=N(At),Price=D(Price(code))};
  var wave=new EsDailyWaveFacts{ClockId=P(bull?"Bull.ATRmax10":"Bear.Fixed15"),Direction=P(bull?"Up":"Down"),Dc=P(new EsDailyEventFact{SourceOrdinal=N(1400,"recordOrdinal"),EventNs=N(At-60_000_000_000),Price=D(6000m)}),LockedThreshold=D(bull?10m:15m),DcInRth=P(new EsDailyFlag(true)),First15Crossing=P(first),First25Crossing=P(first),FirstHalfCrossing=P(first),FirstExtension=P(first)};
  var capability=new EsDailySourceReceipt{SourceVersion=P(EsDailySnapshotCompositionPolicy.ProtectionCapabilityVersion),EventId=P("synthetic-capability-publication"),PayloadSha256=P(new string('1',64))};
  var protection=P(new EsDailyProtectionPolicy{TrailDistance=D(trail),DrawdownAmount=code==EsDailyStrategyCode.MorningBear?D(2000m,"USD"):new(),CapabilityReceipt=P(capability),OpeningCostTreatment=P("ActualFees")});
  return s with{MorningBull=code==EsDailyStrategyCode.MorningBull?P(new EsDailyMorningBullPayload{Wave=P(wave),Protection=protection}):new(),MorningBear=code==EsDailyStrategyCode.MorningBear?P(new EsDailyMorningBearPayload{Wave=P(wave),Protection=protection}):new(),AfternoonBullFade=code==EsDailyStrategyCode.AfternoonBullFade?P(new EsDailyAfternoonBullFadePayload{Wave=P(wave),Protection=protection}):new(),AfternoonBearExtension=code==EsDailyStrategyCode.AfternoonBearExtension?P(new EsDailyAfternoonBearExtensionPayload{Wave=P(wave),Protection=protection}):new()};
 }
 internal static EsDailyOperatorResult Selected(EsDailyStrategySnapshot s)
 {
  var code=s.Identity.StrategyCode;var direction=code==EsDailyStrategyCode.MorningBull?1:-1;var bull=code is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade;
  var native=new EsDailySelectedNativeEntry(s.SnapshotHash!,1407,Price(code),code==EsDailyStrategyCode.MorningBull ? .15m : code==EsDailyStrategyCode.MorningBear ? .5m : null,code==EsDailyStrategyCode.MorningBull ? 6010.25m : code==EsDailyStrategyCode.AfternoonBullFade ? (6000m+Price(code))/2 : null,bull?1:-1,direction);
  var assessment=new EsDailySelectionCandidateAssessment(new("SelectionCandidateAssessment"),"synthetic-assessment",new string('3',64),s.Identity,s.SnapshotHash!,EsDailyParticipation.EligibleCandidate,"TEST.SELECTED_INPUT","Synthetic preceding-stage unit input; not a production group or financial grant.",[new(EsDailySelectedNativeEntryCodec.CheckCode,"Performed","Exact controlled native event",EsDailySelectedNativeEntryCodec.Write(native),new EsDailyCanonicalValue.String(EsDailySelectedNativeEntryCodec.Version),[])],[],new(),new());
  var group=new EsDailySelectionGroupEvidence{GroupId=s.Identity.GroupId,Namespace=s.Identity.Namespace,EvaluationScopeId=s.Identity.EvaluationScopeId,OriginalTriggerId=s.Identity.OriginalTriggerId,ContentHash=new string('4',64),OutcomeCode="ES_DAILY.SOLE_CANDIDATE",FinalSelected=[code],ConsumptionOutcomes=[new(code,"synthetic-opportunity","Consumed",P(new EsDailySourceReceipt{SourceId=P("SyntheticControlled.UnitClaim")}))]};
  return new(){Identity=s.Identity,SnapshotHash=s.SnapshotHash!,DecisionId="synthetic-selection-unit-input",Operator=EsDailyOperator.TradeSelection,ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=EsDailyBusinessDecision.Selected,RecordingIdentity=EsDailyRecordingIdentity.Actor,EvaluatorVersion="SyntheticControlled.PolicyUnit",ReasonCode="TEST.SELECTED_INPUT",Explanation="Isolated policy unit input only; no financial effects",CandidateAssessment=assessment,GroupEvidence=group,Checks=[EsDailyOperatorValidityCodec.Check(At+3_000_000_000,"Explicit synthetic preceding Market/Selection output expiry")]};
 }
}
