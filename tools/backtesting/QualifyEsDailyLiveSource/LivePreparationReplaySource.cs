using System.Runtime.CompilerServices;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Framework.MarketData.DataBento.Interop;
using TomasAI.IFM.Shared.MarketData.Definitions;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
namespace IFM.Qualification.EsDailyLiveSource;

/// <summary>Actual SDK replay for cold factual preparation only. It stops at the SDK replay
/// completion marker and never creates an ITI, workflow admission or financial service.</summary>
public static class LivePreparationReplaySource
{
 public static async IAsyncEnumerable<LiveBootstrapTrade> ReadAsync(LiveCurrentInstrumentReference reference,long replayStartNs,
  int deadlineMilliseconds=120000,[EnumeratorCancellation]CancellationToken token=default,TomasAI.IFM.Application.MarketData.Contracts.Historical.IMarketSessionCalendar? exchangeCalendar=null)
 {
  if(replayStartNs<=0||deadlineMilliseconds is<1000 or>120000||reference.PublisherId==0||reference.InstrumentId==0||string.IsNullOrWhiteSpace(reference.RawSymbol))throw new InvalidDataException("LIVE.BOOTSTRAP_EXPLICIT_SOURCE_REQUIRED");
  if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DATABENTO_API_KEY")))throw new InvalidDataException("LIVE.EXISTING_LICENSED_CREDENTIAL_UNAVAILABLE");
  using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(deadlineMilliseconds);
  var subscription=LiveTradeReplaySubscription.ColdCapture(reference.RawSymbol,replayStartNs);
  using var feed=new DatabentoFeedFactory().CreateTickerFeed(subscription.Options);ISynchronousBatchReader<MarketDataBatch64>? reader=null;
  var epoch=Guid.NewGuid();long ordinal=0,lastEvent=0;var completed=false;var calendar=exchangeCalendar??new CmeFuturesMarketSessionCalendar();
  try{
   feed.Subscribe([subscription.Subscription],TimeSpan.FromSeconds(10));
   feed.Start(TimeSpan.FromSeconds(20),_=>{var list=feed.GetInstruments();if(list.Count!=1||list[0].Instrument.InstrumentId!=reference.InstrumentId||list[0].Instrument.PublisherId!=0&&list[0].Instrument.PublisherId!=reference.PublisherId)throw new InvalidDataException("LIVE.BOOTSTRAP_INSTRUMENT_CONFLICT");reader=feed.GetReader(list[0].Instrument);});
   while(!completed){deadline.Token.ThrowIfCancellationRequested();MarketDataBatch64 batch;
    try{batch=reader!.Read(TimeSpan.FromMilliseconds(250));}catch(TimeoutException){continue;}
    using(batch)for(var index=0;index<batch.Count;index++){
     deadline.Token.ThrowIfCancellationRequested();var raw=batch.Records[index];
     if(raw.Header.RecordKind==MarketRecordKind.TradeReplayComplete){var h=feed.GetHealth();if(h.State!=FeedState.Running||h.TerminalStatus!=DatabentoFeedStatus.Ok)throw new InvalidDataException("LIVE.BOOTSTRAP_REPLAY_UNHEALTHY");completed=true;break;}
     if(raw.Header.RecordKind!=MarketRecordKind.Trade)continue;
     var t=raw.Trade;
     if(t.Header.InstrumentId!=reference.InstrumentId||t.Header.PublisherId!=reference.PublisherId||t.Header.EventTimestampNanoseconds<replayStartNs||t.Header.EventTimestampNanoseconds<lastEvent||t.Size==0||t.Price<=0||t.Price%250_000_000!=0||!LiveWireTradeRules.IsUsableNewTrade(t))throw new InvalidDataException("LIVE.BOOTSTRAP_RAW_SOURCE_CONFLICT");
     lastEvent=t.Header.EventTimestampNanoseconds;
     var date=calendar.GetValueDate(At(t.Header.EventTimestampNanoseconds));
     var source=new FuturesMarketPriceUpdatedRealtimeEvent{Id=Guid.NewGuid(),EntityId=new(reference.Contract,date,AssetTypeId.Futures),EventSource="IN04.IsolatedFactualBootstrap.ActualSdkReplay.v1",SourceDataset="GLBX.MDP3",SourceGenerationId=epoch,
      ReceivedOn=At(t.Header.ReceiveTimestampNanoseconds).UtcDateTime,UpdateSource=FuturesMarketPriceUpdateSource.Trade,
      Price=new(reference.Contract,reference.InstrumentId,reference.PublisherId,AssetTypeId.Futures,date,null,
       new(t.Price/1_000_000_000m,t.Size,t.Header.Sequence,At(t.Header.EventTimestampNanoseconds),At(t.Header.ReceiveTimestampNanoseconds),NormalizedTradeAction.New,StreamEpochId:epoch,TradeOrdinal:++ordinal))};
     yield return new(source,t.Header.EventTimestampNanoseconds,t.Header.ReceiveTimestampNanoseconds);
    }
    await Task.Yield();
   }
   if(ordinal==0)throw new InvalidDataException("LIVE.BOOTSTRAP_NO_GENUINE_TRADES");
  }
  finally{feed.Stop(TimeSpan.FromSeconds(15));}
 }
 static DateTimeOffset At(long ns)=>DateTimeOffset.UnixEpoch.AddTicks(ns/100);
}

