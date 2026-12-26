using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.MarketData.Recovery;
using TomasAI.IFM.Domain.Trade.Shared;
public sealed class RecordedClosingQuoteTests
{
 static readonly DateTime Boundary=new(2026,11,4,21,0,0,DateTimeKind.Utc);
 static long Ns(DateTime t)=>(t.Ticks-DateTime.UnixEpoch.Ticks)*100;
 static StoredPositionClosingQuote Quote()=>new(){ContractId="ES20261218",InstrumentId=1,ValueDate=new(2026,11,4),EventTimestampNanoseconds=Ns(Boundary.AddMilliseconds(-1)),ReceiveTimestampNanoseconds=Ns(Boundary),SourceSequence=10,HasBid=true,Bid=6000,Ask=6000.25m,BidSize=2,AskSize=3};
 [Fact] public void Released_quote_retains_normal_values_and_original_record_hash()
 {var record=new byte[]{1,2,3};var actual=ReplayRecordedPositionClosingQuoteSource.FromReleased(new("ES20261218",1,"GLBX.MDP3"),new(2026,11,4),Boundary,new(Boundary),Quote(),record);Assert.Equal(6000,actual.Quote.Bid);Assert.Equal(64,actual.Quote.EvidenceId.Length);record[0]=9;Assert.Equal(1,actual.OriginalRecord[0]);}
 [Theory][InlineData("FutureReceive")][InlineData("FutureEvent")][InlineData("Crossed")][InlineData("WrongInstrument")][InlineData("ZeroSequence")]
 public void Invalid_or_future_released_inputs_cannot_create_a_mark(string mode)
 {var q=Quote();q=mode switch{"FutureReceive"=>q with{ReceiveTimestampNanoseconds=Ns(Boundary.AddSeconds(1))},"FutureEvent"=>q with{EventTimestampNanoseconds=Ns(Boundary.AddSeconds(1))},"Crossed"=>q with{Bid=7000},"WrongInstrument"=>q with{InstrumentId=2},_=>q with{SourceSequence=0}};Assert.Throws<ReplayNoCoverageException>(()=>ReplayRecordedPositionClosingQuoteSource.FromReleased(new("ES20261218",1,"GLBX.MDP3"),new(2026,11,4),Boundary,new(Boundary),q,[1]));}
}
