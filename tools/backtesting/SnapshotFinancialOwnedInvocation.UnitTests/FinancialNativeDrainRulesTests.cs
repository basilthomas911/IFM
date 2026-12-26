using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

public sealed class FinancialNativeDrainRulesTests
{
 static readonly Guid Clock=Guid.NewGuid(), Journal=Guid.NewGuid(), Native=Guid.NewGuid(), Frame=Guid.NewGuid();
 static FinancialOwnedSubject Subject()=>new(Guid.NewGuid(),1,Clock,Journal,"session","portfolio","fund","account","ES20261218");
 static WorkerV2FinalCut Cut(long raw=1407,ulong apply=1405,long frame=1407,long ns=1200)=>
  new(DateTimeOffset.UnixEpoch.AddTicks(ns/100+(ns%100==0?0:1)),frame,"raw",raw,apply,"ActualFinancialDrainObservation",[new("raw",raw)]);
 static FinancialNativeDrainBoundary Boundary(FinancialOwnedSubject subject,WorkerV2FinalCut? drain=null,long ns=1200)=>
  new("FinancialNativeDrainBoundary.v1",new(subject,Cut(),new("controlled-seal",1,new('a',64))),drain??Cut(),ns,Clock,Native,Journal,"session","ES20261218",(ulong)(drain??Cut()).LastSourceOrdinal,(drain??Cut()).NativeAcknowledgedSequence,Frame);

 [Fact]public void RawOrdinalAndNativeApplySequenceRemainDistinct()
 {var s=Subject();var v=Boundary(s);FinancialNativeDrainRules.Require(s,Native,Cut(),v);Assert.NotEqual(v.LastAcknowledgedOriginalRawOrdinal,v.LastAcknowledgedApplySequence);}
 [Fact]public void DeclaredLaterExitCutDoesNotRewriteEntrySeal()
 {var s=Subject();var v=Boundary(s,Cut(1471,1469,1471,1300),1300);FinancialNativeDrainRules.Require(s,Native,Cut(),v);Assert.Equal(1407,v.EntrySeal.Cut!.LastSourceOrdinal);Assert.Equal(1471,v.ActualDrainCut.LastSourceOrdinal);}
 [Fact]public void Tim03RoundsNanosecondsUpToTheActualClockInstant()
 {var s=Subject();var v=Boundary(s,Cut(ns:1201),1201);FinancialNativeDrainRules.Require(s,Native,Cut(),v);Assert.Equal(DateTimeOffset.UnixEpoch.AddTicks(13),v.ActualDrainCut.BusinessUtc);Assert.Throws<InvalidDataException>(()=>FinancialNativeDrainRules.Require(s,Native,Cut(),v with{ActualDrainCut=v.ActualDrainCut with{BusinessUtc=DateTimeOffset.UnixEpoch.AddTicks(12)}}));}
 [Theory][InlineData("worker")][InlineData("native")][InlineData("journal")][InlineData("session")][InlineData("contract")][InlineData("subject")]
 public void ForeignObservedOwnershipIsRejected(string part)
 {var s=Subject();var v=Boundary(s);v=part switch{"worker"=>v with{WorkerGeneration=Guid.NewGuid()},"native"=>v with{NativeTradeEpoch=Guid.NewGuid()},"journal"=>v with{JournalEpoch=Guid.NewGuid()},"session"=>v with{SourceSessionId="other"},"contract"=>v with{ContractId="other"},_=>v with{EntrySeal=v.EntrySeal with{Subject=s with{RunId=Guid.NewGuid()}}}};Assert.Throws<InvalidDataException>(()=>FinancialNativeDrainRules.Require(s,Native,Cut(),v));}
 [Theory][InlineData("raw")][InlineData("ack")][InlineData("frame")][InlineData("clock")][InlineData("watermark")]
 public void AnyCoordinateRegressionIsRejected(string part)
 {var s=Subject();var cut=part switch{"raw"=>Cut(1406),"ack"=>Cut(apply:1404),"frame"=>Cut(frame:1406),"clock"=>Cut(ns:1100),_=>Cut() with{Sources=[]}};var v=Boundary(s,cut,part=="clock"?1100:1200);Assert.Throws<InvalidDataException>(()=>FinancialNativeDrainRules.Require(s,Native,Cut(),v));}
 [Fact]public void AckCoordinatesMustMatchObservedDrainRatherThanCallerAliases()
 {var s=Subject();var v=Boundary(s);Assert.Throws<InvalidDataException>(()=>FinancialNativeDrainRules.Require(s,Native,Cut(),v with{LastAcknowledgedApplySequence=v.LastAcknowledgedOriginalRawOrdinal}));}
 [Fact]public void SourceCausalIdentityCannotBeMissingOrEmptyAfterAcknowledgement()
 {var s=Subject();var v=Boundary(s);Assert.Throws<InvalidDataException>(()=>FinancialNativeDrainRules.Require(s,Native,Cut(),v with{LastActualSourceCausalFrameId=null}));Assert.Throws<InvalidDataException>(()=>FinancialNativeDrainRules.Require(s,Native,Cut(),v with{LastActualSourceCausalFrameId=Guid.Empty}));}
 [Fact]public void RepeatObservationCannotReplaceSealOrSourceIdentityAtTheSameCut()
 {var s=Subject();var v=Boundary(s);FinancialNativeDrainRules.Require(s,Native,Cut(),v,v);Assert.Throws<InvalidDataException>(()=>FinancialNativeDrainRules.Require(s,Native,Cut(),v with{EntrySeal=v.EntrySeal with{ActualSealReceipt=v.EntrySeal.ActualSealReceipt with{Sha256=new('b',64)}}},v));Assert.Throws<InvalidDataException>(()=>FinancialNativeDrainRules.Require(s,Native,Cut(),v with{LastActualSourceCausalFrameId=Guid.NewGuid()},v));}
 [Fact]public void ObservedStateCannotBeMutatedThroughCallerWatermarkArrays()
 {var s=Subject();var v=Boundary(s);var copy=FinancialNativeDrainRules.Copy(v);v.ActualDrainCut.Sources[0]=new("tampered",1);v.EntrySeal.Cut!.Sources[0]=new("tampered",2);Assert.Equal("raw",copy.ActualDrainCut.Sources[0].SourceId);Assert.Equal("raw",copy.EntrySeal.Cut!.Sources[0].SourceId);}
}
