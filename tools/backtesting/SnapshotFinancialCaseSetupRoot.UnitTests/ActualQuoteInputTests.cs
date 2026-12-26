using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;
using Ifm.SnapshotFinancialNativeJournal;
using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
public sealed class ActualQuoteInputTests
{
 static (LivePublication Publication,NativeJournalBinding Binding) Original(string kind="Publication")
 {
  using var j=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"native-publication.json")));var p=MemoryMarshal.Read<LivePublication>(Convert.FromBase64String(j.RootElement.GetProperty(kind).GetProperty("Base64").GetString()!));Span<byte> bits=stackalloc byte[16];BinaryPrimitives.WriteUInt64LittleEndian(bits,p.Source.GenerationLow);BinaryPrimitives.WriteUInt64LittleEndian(bits[8..],p.Source.GenerationHigh);var worker=new Guid(bits);var b=new NativeJournalBinding(Guid.NewGuid(),7,worker,Guid.NewGuid(),new EsDailySessionEntityId(Guid.NewGuid(),new(2026,11,4),"ES20261218","Controlled.NoHistoryClaim"),Guid.NewGuid(),1,10252,1,0,0,1710,1);return(p,b);
 }
 [Fact]public void Held_actual_native_quote_preserves_exchange_prices_original_time_and_provider_sequence()
 {
  var(p,b)=Original();Assert.Equal(1u,p.Source.Kind);Assert.True(p.TryGetLastQuote(b.Session.Contract,b.Session.Date,out var original));var frame=Guid.NewGuid();var input=FinancialNativeQuoteInput.Read(p,b,p.ObservedAtUtc,frame,31,"backtesting/Controlled/7")!;
  Assert.False(input.Withdraw);Assert.Equal(original.BidPrice,input.Quote.Bid);Assert.Equal(original.AskPrice,input.Quote.Ask);Assert.Equal(original.EventTimestamp.UtcDateTime,input.Quote.MarketTimeUtc);Assert.Equal(original.SourceSequence,input.OriginalSequence);Assert.Equal(7,input.Quote.SourceEpoch);Assert.Equal(31,input.Quote.SourceSequence);Assert.Contains(frame.ToString("N"),input.Quote.MarketDataSource);Assert.NotEqual(b.WorkerGeneration,b.NativeTradeEpoch);
 }
 [Fact]public void Original_trade_publication_does_not_replay_its_cached_quote_into_execution()
 {var(p,b)=Original("TradePublication");Assert.Equal(2u,p.Source.Kind);Assert.Null(FinancialNativeQuoteInput.Read(p,b,p.ObservedAtUtc,Guid.NewGuid(),1,"backtesting/Controlled/7"));}
 [Theory][InlineData("generation")][InlineData("instrument")][InlineData("publisher")][InlineData("date")][InlineData("clock")][InlineData("frame")][InlineData("sequence")]
 public void Foreign_original_publication_or_current_frame_rejects_before_ledger_input(string fault)
 {
  var(p,b)=Original();var now=p.ObservedAtUtc;var frame=Guid.NewGuid();long sequence=31;
  if(fault=="generation")b=b with{WorkerGeneration=Guid.NewGuid()};if(fault=="instrument")b=b with{Instrument=b.Instrument+1};if(fault=="publisher")b=b with{Publisher=2};if(fault=="date")b=b with{Session=b.Session with{Date=new(2026,11,5)}};if(fault=="clock")now=now.AddTicks(1);if(fault=="frame")frame=Guid.Empty;if(fault=="sequence")sequence=0;
  Assert.Throws<InvalidDataException>(()=>FinancialNativeQuoteInput.Read(p,b,now,frame,sequence,"backtesting/Controlled/7"));
 }
}
