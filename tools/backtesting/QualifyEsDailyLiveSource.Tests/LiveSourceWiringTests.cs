using IFM.Qualification.EsDailyLiveSource;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Morning;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Framework.MarketData.DataBento;
using Xunit;
public sealed class LiveSourceWiringTests
{
 const long Ns=1_794_121_200_123_456_789;
 static LivePrefixTrade Prefix(long ns=Ns)=>new(1,ns,ns+31,77,7500m,2,Guid.NewGuid(),0);
 static LiveRawTradeTail Tail(long ns=Ns)=>new(ns,ns+31,77,1,123,7500m,2);
 static TradeRecord64 Wire(long ns=Ns,long receive=Ns+31,decimal price=7500m)=>new(new(123,1,MarketRecordKind.Trade,0,ns,receive,77),(long)(price*1_000_000_000m),2,(byte)'T',0,0);
 [Fact]public void Exact_tail_is_skipped(){var b=new LiveSourceBoundary([Prefix()],Tail());Assert.False(b.AcceptTrade(Wire()));b.CompleteReplay();Assert.True(b.ReplayComplete);}
 [Fact]public void Both_receive_observations_are_preserved(){var b=new LiveSourceBoundary([Prefix()],Tail());Assert.False(b.AcceptTrade(Wire(receive:Ns+32)));Assert.Equal(Ns+31,b.Attestation!.OriginalPrefixTail.ReceiveNs);Assert.Equal(Ns+32,b.Attestation.MatchedReplayTail.ReceiveNs);Assert.Equal(1,b.Attestation.ReceiveTimestampDeltaNs);}
 [Fact]public void Missing_overlap_cannot_complete(){var b=new LiveSourceBoundary([Prefix()],Tail());Assert.Throws<InvalidDataException>(b.CompleteReplay);}
 [Fact]public void Duplicate_tail_rejected(){var b=new LiveSourceBoundary([Prefix()],Tail());b.AcceptTrade(Wire());Assert.Throws<InvalidDataException>(()=>b.AcceptTrade(Wire()));}
 [Fact]public void Ambiguous_exact_tuple_rejected(){var a=Prefix();Assert.Throws<InvalidDataException>(()=>new LiveSourceBoundary([a,a with{Ordinal=2,SourceIdentity=Guid.NewGuid()}],Tail()));}
 [Fact]public void Wrong_tail_context_rejected(){Assert.Throws<InvalidDataException>(()=>new LiveSourceBoundary([Prefix()],Tail() with{Price=7500.25m}));}
 [Theory][InlineData(14,29,false)][InlineData(14,30,true)][InlineData(20,44,true)][InlineData(20,45,false)]
 public void Actual_Rth_window(int h,int m,bool expected){Assert.Equal(expected,LiveSourceWindow.IsRth(new(2026,12,31,h,m,0,TimeSpan.Zero),new(2026,12,31)));}
 [Fact]public void Different_date_rejected(){Assert.False(LiveSourceWindow.IsRth(new(2026,12,31,15,0,0,TimeSpan.Zero),new(2026,12,30)));}
 [Fact]public void Freshness_rejects_future_and_stale(){var at=DateTimeOffset.UnixEpoch.AddTicks(Ns/100);Assert.True(LiveSourceWindow.IsFresh(Ns,at));Assert.False(LiveSourceWindow.IsFresh(Ns+100,at));Assert.False(LiveSourceWindow.IsFresh(Ns,at.AddSeconds(2.001)));}
 [Fact]public void Genuine_Iti_covers_same_row_milestone_once(){var actual=new Counter();var slot=new LiveMilestoneCoalescer(actual);slot.Enqueue(new(),null!);slot.CompleteRow(true,true);Assert.Equal(0,actual.Count);Assert.Equal(1,slot.CoveredByActualIti);}
 [Fact]public void Genuine_milestone_without_Iti_forwarded_once(){var actual=new Counter();var slot=new LiveMilestoneCoalescer(actual);slot.Enqueue(new(),null!);slot.CompleteRow(false,true);slot.CompleteRow(false,true);Assert.Equal(1,actual.Count);}
 [Fact]public void Bootstrap_intent_not_forwarded(){var actual=new Counter();var slot=new LiveMilestoneCoalescer(actual);slot.Enqueue(new(),null!);slot.CompleteRow(false,false);Assert.Equal(0,actual.Count);}
 [Fact]public void Slot_never_becomes_backlog(){var slot=new LiveMilestoneCoalescer(new Counter());slot.Enqueue(new(),null!);Assert.Throws<InvalidOperationException>(()=>slot.Enqueue(new(),null!));}
 [Fact]public void Closed_or_shortened_session_cannot_launch_full_observation()
 {
  var date=new DateOnly(2026,12,31);var open=new DateTimeOffset(2026,12,31,14,30,0,TimeSpan.Zero);var flat=open.AddHours(3.5);long N(DateTimeOffset x)=>(x.UtcTicks-DateTime.UnixEpoch.Ticks)*100;
  Assert.False(LiveSourceWindow.IsPreparedRth(open,date,N(open),N(flat),false,TimeSpan.FromSeconds(45)));
  Assert.False(LiveSourceWindow.IsPreparedRth(flat.AddSeconds(-20),date,N(open),N(flat),true,TimeSpan.FromSeconds(45)));
  Assert.True(LiveSourceWindow.IsPreparedRth(flat.AddSeconds(-60),date,N(open),N(flat),true,TimeSpan.FromSeconds(45)));
 }
 [Fact]public void Corrections_are_not_relabelled_new_trades(){var h=new MarketRecordHeader32(123,1,MarketRecordKind.Trade,0,Ns,Ns+31,77);Assert.False(LiveWireTradeRules.IsUsableNewTrade(new(h,7500_000_000_000,2,(byte)'C',0,0)));Assert.True(LiveWireTradeRules.IsUsableNewTrade(new(h,7500_000_000_000,2,(byte)'T',0,0)));}
 [Fact]public void Actual_normal_detector_publication_covers_same_row_milestone()
 {
  var at=DateTime.UnixEpoch.AddTicks(Ns/100);var atr=new DailyItiAtrThreshold("ES20270319",10,at.AddMinutes(-1),at.AddMinutes(-1),1);
  var detector=new EsMorningDetectorStream(EsMorningDetectorKind.AtrFloor10,"ES20270319",new(2026,12,31));
  Assert.True(detector.Advance(1,Guid.NewGuid(),Ns,7500,atr).Bootstrap);
  var candidate=detector.Advance(2,Guid.NewGuid(),Ns+100,7490,atr);Assert.True(candidate.Published);Assert.False(candidate.Bootstrap);
  var actual=new Counter();var slot=new LiveMilestoneCoalescer(actual);slot.Enqueue(new(),null!);slot.CompleteRow(candidate.Published&&!candidate.Bootstrap,true);
  Assert.Equal(0,actual.Count);Assert.Equal(1,slot.CoveredByActualIti);
 }
 sealed class Counter:IEsDailyNativePriceObservationIngress{public int Count;public EsDailySnapshotIngressReceipt Enqueue(GenerateFuturesItiSignalCommand s,EsDailyFactOnlyNativePublication p,CancellationToken t=default){Count++;return new("Observed",0,0);}}
}
