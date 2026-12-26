using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class ContractTests
{
 static readonly EsDailyCanonicalLimits Limits=new(64,4*1024*1024,10000);
 static EsDailyStrategySnapshot Missing(EsDailyStrategyCode code=EsDailyStrategyCode.MorningBull)
 {
  var trigger=Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");var name=code.ToString();
  return new(){Identity=new(new("EsDailyStrategySnapshot"),"contract-test","scope",trigger,EsDailyCanonicalIdentity.EvaluationId("contract-test","scope",trigger,name,Limits),EsDailyCanonicalIdentity.SnapshotId("contract-test","scope",trigger,name,Limits),EsDailyCanonicalIdentity.GroupId("contract-test","scope",trigger,Limits),code,"Daily","test.v1")};
 }
 [Fact]public void EveryTargetCapturesAllMissingBusinessDataWithoutAdmission()
 {
  foreach(var code in Enum.GetValues<EsDailyStrategyCode>()){
   var snapshot=Missing(code);Assert.Empty(EsDailyContractStructure.ValidateSnapshot(snapshot));
   var copy=EsDailySnapshotWire.Deserialize(EsDailySnapshotWire.Serialize(snapshot,Limits),Limits);
   Assert.Equal(EsDailyFieldStatus.NotCaptured,copy.Market.Status);Assert.Equal(EsDailySnapshotWire.Hash(snapshot,Limits),copy.SnapshotHash);
  }
 }
 [Fact]public void MissingZeroAndRawNanRemainDifferentAndEncodable()
 {
  var snapshot=Missing() with{Trigger=EsDailyField<EsDailyTrigger>.Present(new(){Price=EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Decimal,"points","test","0"))}),DcIndicators=EsDailyField<EsDailyIndicatorFacts>.Present(new(){Ema20=EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Float64,"points","test",BitsHex:"7ff8000000000001"))})};
  Assert.Empty(EsDailyContractStructure.ValidateSnapshot(snapshot));Assert.NotEqual(EsDailySnapshotWire.Hash(Missing(),Limits),EsDailySnapshotWire.Hash(snapshot,Limits));
  Assert.Equal("7ff8000000000001",EsDailySnapshotWire.Deserialize(EsDailySnapshotWire.Serialize(snapshot,Limits),Limits).DcIndicators.Value!.Ema20.Value!.BitsHex);
 }
 [Fact]public void StrictWireRejectsDuplicatesVersionsHashesAndWrongIdentity()
 {
  var json=Encoding.UTF8.GetString(EsDailySnapshotWire.Serialize(Missing(),Limits));
  Assert.ThrowsAny<Exception>(()=>EsDailySnapshotWire.Deserialize(Encoding.UTF8.GetBytes(json.Replace("\"major\":1","\"major\":1,\"major\":1")),Limits));
  foreach(var replacement in new[]{"\"major\":2","\"major\":0","\"major\":null"})Assert.ThrowsAny<Exception>(()=>EsDailySnapshotWire.Deserialize(Encoding.UTF8.GetBytes(json.Replace("\"major\":1",replacement)),Limits));
  Assert.ThrowsAny<Exception>(()=>EsDailySnapshotWire.Deserialize(Encoding.UTF8.GetBytes(json.Replace("\"major\":1,","")),Limits));
  Assert.ThrowsAny<Exception>(()=>EsDailySnapshotWire.Deserialize(Encoding.UTF8.GetBytes(json.Replace("\"minor\":0","\"minor\":1")),Limits));
  Assert.ThrowsAny<Exception>(()=>EsDailySnapshotWire.Deserialize(Encoding.UTF8.GetBytes(json.Replace("EsDailyCanonical.v1","other")),Limits));
  Assert.ThrowsAny<Exception>(()=>EsDailySnapshotWire.Serialize(Missing() with{Identity=Missing().Identity with{EvaluationId="esdaily.eval.v1:"+new string('0',64)}},Limits));
  Assert.ThrowsAny<Exception>(()=>EsDailySnapshotWire.Serialize(Missing() with{SnapshotHash=new string('0',64)},Limits));
 }
 [Fact]public void StrictWireRejectsMalformedUtf8AndExplicitBounds()
 {
  Assert.ThrowsAny<Exception>(()=>EsDailySnapshotWire.Deserialize(new byte[]{0xff,0xfe},Limits));
  Assert.ThrowsAny<Exception>(()=>EsDailySnapshotWire.Deserialize(EsDailySnapshotWire.Serialize(Missing(),Limits),Limits with{MaxBytes=10}));
  Assert.ThrowsAny<Exception>(()=>EsDailySnapshotWire.Serialize(Missing(),Limits with{MaxDepth=2}));
 }
 static EsDailyOperatorResult Result(EsDailyOperator stage,EsDailyBusinessDecision decision)=>new(){DecisionId="decision",Identity=Missing().Identity,SnapshotHash=new string('1',64),Operator=stage,ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=decision,RecordingIdentity=EsDailyRecordingIdentity.Actor,EvaluatorVersion="test",ReasonCode="test",Explanation="actual test decision"};
 [Fact]public void FiveOperatorPositiveDecisionsAreDistinctAndControllersCannotInventThem()
 {
  var positives=new[]{EsDailyBusinessDecision.Eligible,EsDailyBusinessDecision.Eligible,EsDailyBusinessDecision.Selected,EsDailyBusinessDecision.Composed,EsDailyBusinessDecision.RiskApproved};
  foreach(var stage in Enum.GetValues<EsDailyOperator>()){
   var result=Result(stage,positives[(int)stage-1]);Assert.Empty(EsDailyContractStructure.ValidateResult(result));
   Assert.NotEmpty(EsDailyContractStructure.ValidateResult(result with{RecordingIdentity=EsDailyRecordingIdentity.Controller}));
   Assert.NotEmpty(EsDailyContractStructure.ValidateResult(result with{BusinessDecision=EsDailyBusinessDecision.NoDecision}));
  }
 }
 [Fact]public void OperationalAndBlockedResultsRequireTruthfulDisposition()
 {
  var result=Result(EsDailyOperator.TradeSelection,EsDailyBusinessDecision.Selected);
  Assert.NotEmpty(EsDailyContractStructure.ValidateResult(result with{ExecutionStatus=EsDailyExecutionStatus.Pending}));
  Assert.Empty(EsDailyContractStructure.ValidateResult(result with{ExecutionStatus=EsDailyExecutionStatus.Pending,BusinessDecision=null}));
  foreach(var state in new[]{EsDailyExecutionStatus.Failed,EsDailyExecutionStatus.TimedOut,EsDailyExecutionStatus.Interrupted}){
   Assert.NotEmpty(EsDailyContractStructure.ValidateResult(result with{ExecutionStatus=state}));
   Assert.Empty(EsDailyContractStructure.ValidateResult(result with{ExecutionStatus=state,BusinessDecision=EsDailyBusinessDecision.NoDecision}));
  }
  Assert.NotEmpty(EsDailyContractStructure.ValidateResult(result with{ExecutionStatus=EsDailyExecutionStatus.NotExecuted,BusinessDecision=EsDailyBusinessDecision.NoDecision}));
  Assert.Empty(EsDailyContractStructure.ValidateResult(result with{ExecutionStatus=EsDailyExecutionStatus.NotExecuted,BusinessDecision=EsDailyBusinessDecision.NoDecision,RecordingIdentity=EsDailyRecordingIdentity.Controller}));
  Assert.NotEmpty(EsDailyContractStructure.ValidateResult(result with{BusinessDecision=EsDailyBusinessDecision.BlockedByUpstream}));
  Assert.Empty(EsDailyContractStructure.ValidateResult(result with{BusinessDecision=EsDailyBusinessDecision.BlockedByUpstream,PreviousResults=[new("prior",new string('2',64),EsDailyOperator.MarketCondition)]}));
 }
 [Fact]public void SourceAbsenceRequiresTruthfulWatermarkAndInconsistentNumberTypesReject()
 {
  var bad=Missing() with{Trigger=new(){Status=EsDailyFieldStatus.NotObserved}};
  Assert.NotEmpty(EsDailyContractStructure.ValidateSnapshot(bad));
  var raw=Missing() with{Trigger=new(){Status=EsDailyFieldStatus.SourceFault,RawDiagnostic="malformed producer bytes"}};
  Assert.Empty(EsDailyContractStructure.ValidateSnapshot(raw));
  var number=new EsDailyNumber(EsDailyNumericType.Int64,"ns","test",ExactText:"9223372036854775808");
  Assert.NotEmpty(EsDailyContractStructure.ValidateSnapshot(Missing() with{Trigger=EsDailyField<EsDailyTrigger>.Present(new(){Price=EsDailyField<EsDailyNumber>.Present(number)})}));
 }
 [Fact]public void ImmutableCollectionsDoNotAliasMutableSourceLists()
 {
  var original=new List<EsDailyWindow>{new()};var roster=new EsDailyWindowRoster{Items=original.ToImmutableArray()};original.Clear();Assert.Single(roster.Items);
 }
 [Fact]public void ControlEventsNeverOccupyCanonicalTerminalSlotAndResultLinksAreStructural()
 {
  var result=Result(EsDailyOperator.RiskManagement,EsDailyBusinessDecision.RiskApproved);
  Assert.NotEmpty(EsDailyContractStructure.ValidateTerminalResult(result with{ExecutionStatus=EsDailyExecutionStatus.Running,BusinessDecision=null}));
  Assert.Empty(EsDailyContractStructure.ValidateTerminalResult(result));
  Assert.NotEmpty(EsDailyContractStructure.ValidateResult(result with{Identity=result.Identity with{Schema=new("Wrong")}}));
  Assert.NotEmpty(EsDailyContractStructure.ValidateResult(result with{Explanation=""}));
  Assert.NotEmpty(EsDailyContractStructure.ValidateResult(result with{SnapshotHash="invalid"}));
  Assert.NotEmpty(EsDailyContractStructure.ValidateResult(result with{Identity=result.Identity with{GroupId="esdaily.group.v1:"+new string('0',64)}},Limits));
 }
}
