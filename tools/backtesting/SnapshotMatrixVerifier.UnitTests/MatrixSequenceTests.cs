using System.Collections.Immutable;
using System.Text.Json;
using Ifm.SnapshotMatrixVerifier;
using Ifm.SnapshotOpeningVerifier.UnitTests;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotMatrixVerifier.UnitTests;
public sealed class MatrixSequenceTests
{
 static ExpectedGroup Expected(string group,string disposition)=>new(group,[],new("ES_DAILY.NO_CANDIDATE",[],[],[],[new(EsDailyStrategyCode.MorningBull,disposition,"DC1.MorningBull")]));
 static EsDailySelectionGroupEvidence Group(string group,string disposition,string key="original-dc-key",string receipt="original-claim")
 {
  var rows=Enum.GetValues<EsDailyStrategyCode>().Select(t=>OpeningVerifierTests.Expected(OpeningVerifierTests.Snapshot(t))[2]).ToArray();var id=rows[0].Identity;
  var value=new EsDailySelectionGroupEvidence{GroupId=group,Namespace=id.Namespace,EvaluationScopeId=id.EvaluationScopeId,OriginalTriggerId=id.OriginalTriggerId,OutcomeCode="ES_DAILY.NO_CANDIDATE",ContentHash="",Assessments=rows.Select(r=>new EsDailySelectionCandidateAssessment(new("SelectionCandidateAssessment"),r.DecisionId,"",r.Identity,r.SnapshotHash,EsDailyParticipation.ExcludedKnownNoCandidate,"fixture","Controlled evidence only",[],[],new(),new())).ToImmutableArray(),ConsumptionOutcomes=[new(EsDailyStrategyCode.MorningBull,key,disposition,EsDailyField<EsDailySourceReceipt>.Present(new(){EventId=EsDailyField<string>.Present(receipt)}))]};return Rehash(value);
 }
 static EsDailySelectionGroupEvidence Rehash(EsDailySelectionGroupEvidence value){var n=JsonSerializer.SerializeToNode(value,EsDailySnapshotJson.CreateOptions())!.AsObject();n.Remove("contentHash");return value with{ContentHash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(n)),new(128,1048576,100000))};}
 static List<string> Sequence(EsDailySelectionGroupEvidence first,ExpectedGroup firstExpected,EsDailySelectionGroupEvidence second,ExpectedGroup secondExpected)
 {
  var errors=new List<string>();var aliases=new Dictionary<string,(string,string,string)>();var keys=new Dictionary<string,string>();void Require(bool yes,string code){if(!yes)errors.Add(code);}MatrixVerifier.VerifyResolution(first,firstExpected,aliases,keys,Require);MatrixVerifier.VerifyResolution(second,secondExpected,aliases,keys,Require);return errors;
 }
 [Theory][InlineData("Consumed")][InlineData("Closed")]
 public void OneShotReceiptSurvivesLaterGroupWithoutReopening(string first)=>Assert.Empty(Sequence(Group("one",first),Expected("one",first),Group("two","Already"+first),Expected("two","Already"+first)));
 [Theory][InlineData("Consumed")][InlineData("Closed")]
 public void ASecondActualClaimCannotReopenSameOpportunity(string first)=>Assert.Contains("CONSUMPTION.NO_REOPEN",Sequence(Group("one",first),Expected("one",first),Group("two",first),Expected("two",first)));
 [Theory][InlineData("key")][InlineData("receipt")]
 public void ChangedKeyOrReceiptCannotMasqueradeAsSameOriginalDC(string changed)=>Assert.Contains("CONSUMPTION.SAME_ORIGINAL_KEY_RECEIPT",Sequence(Group("one","Consumed"),Expected("one","Consumed"),Group("two","AlreadyConsumed",changed=="key"?"different":"original-dc-key",changed=="receipt"?"different":"original-claim"),Expected("two","AlreadyConsumed")));
 [Fact] public void NewAliasCannotConcealReuseOfSameConsumedKey()
 {
  var second=Expected("two","Consumed");second=second with{Resolution=second.Resolution with{Consumption=[new(EsDailyStrategyCode.MorningBull,"Consumed","DifferentDC")]}};
  Assert.Contains("CONSUMPTION.DISTINCT_ALIAS",Sequence(Group("one","Consumed"),Expected("one","Consumed"),Group("two","Consumed"),second));
 }
 [Fact] public void UnknownPeerCannotBeSilentlyRemovedFromGroupOutcome()
 {
  var second=Rehash(Group("two","AlreadyConsumed") with{Unknown=[EsDailyStrategyCode.MorningBear],OutcomeCode="ES_DAILY.SELECTION_GROUP_UNAVAILABLE"});Assert.Contains("GROUP.EXACT_OUTCOME",Sequence(Group("one","Consumed"),Expected("one","Consumed"),second,Expected("two","AlreadyConsumed")));
 }
 [Fact] public void MissingPriorGroupCannotStartWithAlreadyConsumedReceipt()
 {
  var errors=new List<string>();MatrixVerifier.VerifyResolution(Group("two","AlreadyConsumed"),Expected("two","AlreadyConsumed"),new(),new(),(yes,code)=>{if(!yes)errors.Add(code);});Assert.Contains("CONSUMPTION.INITIAL_ONE_SHOT",errors);
 }
 [Theory][InlineData("hash")][InlineData("roster")][InlineData("missingClaim")]
 public void GroupEvidenceMustRemainExactAndCanonical(string fault)
 {
  var second=Group("two","AlreadyConsumed");second=fault switch{"hash"=>second with{ContentHash="wrong"},"roster"=>Rehash(second with{Assessments=second.Assessments[..3]}),_=>Rehash(second with{ConsumptionOutcomes=[]})};Assert.NotEmpty(Sequence(Group("one","Consumed"),Expected("one","Consumed"),second,Expected("two","AlreadyConsumed")));
 }
}
