using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using System.Collections.Immutable;
using System.Text.Json;
using MessagePack;
using Ifm.SnapshotNativeTape;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
public sealed class CausalNativeTapeTests
{
 static string Root=>Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../../"));
 static string Evidence=>Path.Combine(Root,".artifacts/sp12/causal-native-tape-v2");
 static readonly string OriginalRoot="E:/IFM/Backtesting/RetiredDependencies/ifm-dr1-blockers-20261224T180204Z/ifm/.artifacts/blocker-resolution/prepared-data/morning-bull-daily-futures-v2-case-v13";
 static byte[] Original()=>File.ReadAllBytes(Path.Combine(OriginalRoot,"es-events.dbn"));
 static NativeSeedHeader Header()=>JsonSerializer.Deserialize<NativeSeedHeader>(File.ReadAllBytes(Path.Combine(Evidence,"native-seed-header.json")),EsDailySnapshotJson.CreateOptions())!;
 static byte[] Checkpoint()=>File.ReadAllBytes(Path.Combine(Evidence,"actual-opening-native-checkpoint.messagepack"));
 static ImmutableArray<NativeTapeRow> Future(){var h=Header();return NativeTapeDataContract.ReadOriginal(Original()).Where(r=>r.Ordinal>h.ThroughOrdinal&&r.Ordinal<=1471).ToImmutableArray();}
 static FuturesItiSignalV2ReadModel Seed()=>NativeTapeDataContract.ReadSeed(Header(),Checkpoint(),NativeTapeDataContract.Hash(Original()),EsDailyOriginalAsymmetricCompute.Policy,10);
 static FuturesItiSignalV2ReadModel Advance(FuturesItiSignalV2ReadModel? current,NativeTapeRow row)=>new EsDailyOriginalAsymmetricDetector().Advance("ES20261218",new(2026,11,4),DateTime.UnixEpoch.AddTicks(row.EventNs/100),(double)row.TradePrice,10,current)??current!;
 [Fact]public void CausalPrefixAndRestoredCheckpointHaveBitExactNativeStateWithoutReadingFutureRows()
 {
  FuturesItiSignalV2ReadModel? state=null;foreach(var r in NativeTapeDataContract.ReadOriginal(Original()).Take(1407).Where(r=>r.Action=="T"))state=Advance(state,r);
  Assert.Equal(Checkpoint(),MessagePackSerializer.Serialize(state));Assert.Equal(6000,state!.TrendPrice);Assert.Equal(6000,state.TrendExtreme);Assert.Equal(10,state.Threshold);Assert.Equal(Seed(),state);
 }
 [Fact]public void ExactCompleteFutureSliceDerivesExtensionWithoutAnInjectedNativeEvent()
 {
  var h=Header();var verified=NativeTapeDataContract.VerifyContinuation(Original(),h,1471,Future());Assert.Equal(64,verified.Length);Assert.Equal(4,verified.Count(r=>r.Action=="M"));Assert.Equal(60,verified.Count(r=>r.Action=="T"));var state=Seed();var extensions=new List<long>();
  foreach(var row in verified.Where(r=>r.Action=="T")){var next=Advance(state,row);if(!ReferenceEquals(state,next)&&next.IntrinsicTimeMode==IntrinsicTimeModeType.TrendOvershootExtended&&next.IntrinsicTimeTrend==IntrinsicTimeTrendType.UpTrend)extensions.Add(row.Ordinal);state=next;}
  Assert.Equal(new long[]{1469},extensions);Assert.Equal(6010.25,state.TrendExtreme);
 }
 [Theory][InlineData(true)][InlineData(false)]public void SeedHashAndScopeCorruptionAreRejected(bool bytes)
 {
  var h=Header();var checkpoint=Checkpoint();if(bytes)checkpoint[^1]^=1;else h=h with{Contract="ES20270319"};Assert.ThrowsAny<Exception>(()=>NativeTapeDataContract.ReadSeed(h,checkpoint,NativeTapeDataContract.Hash(Original()),EsDailyOriginalAsymmetricCompute.Policy,10));
 }
 [Fact]public void SelfConsistentHashCannotMakeAnInventedNativeExtremeCausallyAuthentic()
 {
  var invented=Seed() with{TrendExtreme=6010.25};var bytes=MessagePackSerializer.Serialize(invented);var header=Header() with{CheckpointSha256=NativeTapeDataContract.Hash(bytes)};
  _=NativeTapeDataContract.ReadSeed(header,bytes,NativeTapeDataContract.Hash(Original()),EsDailyOriginalAsymmetricCompute.Policy,10);
  Assert.Throws<InvalidDataException>(()=>NativeTapeDataContract.VerifyCausalSeed(Original(),header,bytes,1407,1793802780000000000,10));
 }
 [Fact]public void FutureCutCannotReplaceTheSnapshotBoundOriginalCut()
 {
  var shifted=Header() with{ThroughOrdinal=1469,ThroughEventNs=1793802840000000000};Assert.Throws<InvalidDataException>(()=>NativeTapeDataContract.VerifyCausalSeed(Original(),shifted,Checkpoint(),1407,1793802780000000000,10));
  Assert.Equal(Seed(),NativeTapeDataContract.VerifyCausalSeed(Original(),Header(),Checkpoint(),1407,1793802780000000000,10));
 }
 [Fact]public void FutureGapReorderAndChangedOriginalValuesAreRefused()
 {
  var f=Future();Assert.Throws<InvalidDataException>(()=>NativeTapeDataContract.VerifyContinuation(Original(),Header(),1471,f.RemoveAt(10)));
  Assert.Throws<InvalidDataException>(()=>NativeTapeDataContract.VerifyContinuation(Original(),Header(),1471,f.SetItem(2,f[3]).SetItem(3,f[2])));
  Assert.Throws<InvalidDataException>(()=>NativeTapeDataContract.VerifyContinuation(Original(),Header(),1471,f.SetItem(2,f[2] with{TradePrice=f[2].TradePrice+.25m})));
 }
 [Fact]public void IdenticalImmediateDeliveryDuplicateIsSuppressedAndConflictIsRefused()
 {
  var f=Future();Assert.Equal(f.ToArray(),NativeTapeDataContract.VerifyContinuation(Original(),Header(),1471,f.Insert(2,f[1])).ToArray());
  Assert.Throws<InvalidDataException>(()=>NativeTapeDataContract.VerifyContinuation(Original(),Header(),1471,f.Insert(2,f[1] with{Hash=new('0',64)})));
 }
 [Fact]public void TruncatedOriginalAndIncompleteTailDoNotClaimContinuity()
 {
  Assert.Throws<InvalidDataException>(()=>NativeTapeDataContract.ReadOriginal(Original()[..^1]));Assert.Throws<InvalidDataException>(()=>NativeTapeDataContract.VerifyContinuation(Original(),Header(),1471,Future()[..^1]));
 }
 [Fact]public void RealMonitorArithmeticAcceptsDerivedExtensionOnControlledUncommittedPositionWithoutLegacyAcceptedDecision()
 {
  var future=Future();var opening=future.Single(r=>r.Ordinal==1408);var seed=Seed();var owner=Guid.Parse("fb69ccca-ce95-445c-a601-e4bdb57e2b1b");
  // Synthetic math fixture only: no actual broker fill, financial receipt or execution readiness is claimed.
  var monitor=new EsDailyPositionMonitoring{DecisionId=Guid.Parse("d0323056-ac2f-4516-95ba-95a7de620b46"),ExecutionId=Guid.Parse("7f871780-a231-4ebd-a98b-d5b71331d243"),Policy=EsDailyPolicyIds.Morning,Contract=seed.ContractId,Date=seed.ValueDate,SourceEpoch=owner,Direction=1,FillNs=opening.ReceiveNs,FillPrice=opening.Ask,TrailDistance=10,Extreme=opening.Ask,Stop=opening.Ask-10,Target=(decimal)EsDailyOriginalAsymmetricCompute.ProjectCandidateExtension(seed,seed.IntrinsicTime,(decimal)seed.IntrinsicPrice)!,LastOrdinal=0,LastNs=opening.ReceiveNs,LastPrice=opening.Ask,FlattenUtc=new(2026,11,4,20,55,0,DateTimeKind.Utc)};
  long ordinal=0;foreach(var row in future.Where(r=>r.Action=="T")){var next=Advance(seed,row);var extension=!ReferenceEquals(seed,next)&&next.IntrinsicTimeMode==IntrinsicTimeModeType.TrendOvershootExtended&&next.IntrinsicTimeTrend==IntrinsicTimeTrendType.UpTrend;seed=next;monitor=EsDailyMonitoring.Observe(monitor,new(owner,seed.ContractId,seed.ValueDate,++ordinal,row.EventNs,row.TradePrice,row.Size,extension,extension?1:0));}
  Assert.Equal("PLAN.ES_DAILY.NATIVE_EXTENSION",monitor.ExitReason);Assert.Equal(60,monitor.ExitOrdinal);Assert.Equal(1793802840000000000,monitor.ExitNs);
  var firstExecutableClose=future.First(r=>r.Action=="M"&&r.EventNs>=monitor.ExitNs&&r.Bid>=monitor.LastPrice);Assert.Equal(1471,firstExecutableClose.Ordinal);
  using var preset=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(OriginalRoot,"preset.json")));var fees=2*preset.RootElement.GetProperty("CommissionPerContractSideUsd").GetDecimal();var net=(firstExecutableClose.Bid-opening.Ask)*50-fees;Assert.Equal(6002.25m,opening.Ask);Assert.Equal(6010.25m,firstExecutableClose.Bid);Assert.Equal(2,fees);Assert.Equal(398,net);Assert.Equal(50398,50000+net);
 }
}

