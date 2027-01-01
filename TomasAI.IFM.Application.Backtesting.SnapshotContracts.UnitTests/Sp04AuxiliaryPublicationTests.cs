using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
public sealed class Sp04AuxiliaryPublicationTests
{
 static readonly Guid Id=Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
 static EsDailySnapshotCaptureTrigger Trigger()=>new("namespace","scope",Id,EventNs:100,KnowledgeCutNs:120,
  InstrumentFacts:EsDailyField<EsDailyInstrumentSession>.Present(new(){Contract=EsDailyField<string>.Present("ES20261218"),ValueDate=EsDailyField<string>.Present("2026-11-04")}));
 static EsDailyStrategySnapshot Snapshot()=>new(){Identity=new(new("EsDailyStrategySnapshot"),"namespace","scope",Id,"evaluation","snapshot","group",EsDailyStrategyCode.MorningBull,"Daily","test")};
 static EsDailySnapshotAuxiliaryPublication Publication(long available=110,long effective=90)=>new("namespace","scope","ES20261218","2026-11-04","published-config",available,effective,
  ImmutableDictionary<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget>.Empty.Add(EsDailyStrategyCode.MorningBull,new(){Configuration=EsDailyField<EsDailyResolvedConfiguration>.Present(new(){BundleId=EsDailyField<string>.Present("authorized-publication")})}));
 [Fact] public void IndependentConfigurationDoesNotRequireNativeEpochOrdinalOrWave()
 {
  var captured=EsDailySnapshotAuxiliaryCapture.Apply(Snapshot(),Trigger(),[Publication()]);
  Assert.Equal("authorized-publication",captured.Configuration.Value!.BundleId.Value);Assert.Null(captured.MorningBull.Value!.Wave.Value);Assert.Equal(EsDailyFieldStatus.NotCaptured,captured.Trigger.Status);
 }
 [Fact] public void RealCaptureRouteIncludesIndependentPublicationWhenNativeViewIsMissing()
 {
  var captured=EsDailySnapshotCapture.Capture(Trigger(),null,new(128,4*1024*1024,100000),[Publication()]);
  Assert.Equal(4,captured.Length);
  var bull=captured.Single(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull);
  Assert.Equal("authorized-publication",bull.Configuration.Value!.BundleId.Value);
  Assert.Null(bull.MorningBull.Value!.Wave.Value);Assert.NotNull(bull.SnapshotHash);
 }
 [Fact] public void LateReadyAndFutureCorrectionsApplyOnlyToLaterGenuineCuts()
 {
  Assert.Null(EsDailySnapshotAuxiliaryCapture.Apply(Snapshot(),Trigger(),[Publication(121)]).Configuration.Value);
  Assert.Null(EsDailySnapshotAuxiliaryCapture.Apply(Snapshot(),Trigger(),[Publication(effective:101)]).Configuration.Value);
  Assert.NotNull(EsDailySnapshotAuxiliaryCapture.Apply(Snapshot(),Trigger() with{KnowledgeCutNs=130,EventNs=110},[Publication(121,101)]).Configuration.Value);
 }
 [Fact] public void ContractScopeAndSessionMismatchesCannotRepinSnapshot()
 {
  var publication=Publication();
  foreach(var wrong in new[]{publication with{Contract="ES20270319"},publication with{EvaluationScopeId="other"},publication with{SessionDate="2026-11-05"}})
   Assert.Null(EsDailySnapshotAuxiliaryCapture.Apply(Snapshot(),Trigger(),[wrong]).Configuration.Value);
 }
}
