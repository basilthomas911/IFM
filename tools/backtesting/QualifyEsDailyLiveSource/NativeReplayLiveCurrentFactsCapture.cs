using System.Collections.Immutable;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesEmaSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Realtime.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
namespace IFM.Qualification.EsDailyLiveSource;
public sealed record LiveBootstrapTrade(FuturesMarketPriceUpdatedRealtimeEvent Source,long EventNs,long ReceiveNs);
/// <summary>Factual SDK bootstrap through normal kernels; modeled event-time publication identities are explicit.
/// No original actor-event claim, financial owner or strategy dispatch belongs in this preparation.</summary>
public sealed class NativeReplayLiveCurrentFactsCapture(LiveCurrentInstrumentReference reference,IMarketSessionCalendar calendar,TimeProvider physicalClock,long requestedReplayStartNs,Func<CancellationToken,IAsyncEnumerable<LiveBootstrapTrade>> actualReplay,LiveBootstrapBarSeed? seed=null):ILiveCurrentFactsCapture
{
 public const string BootstrapModel="IN04.DerivedHistoricalBootstrap.EventTime.NormalKernels.v1";
 public bool TradeSourceReplayRequested=>true;
 public async Task<LiveCurrentFactsCapture> ReadAsync(string currentContract,DateOnly session,CancellationToken token)
 {
  if(reference.Contract!=currentContract||reference.SessionDate!=session||reference.PublisherId==0||reference.InstrumentId==0||string.IsNullOrWhiteSpace(reference.OriginalIdentity))throw new InvalidDataException("IN04.LIVE.BOOTSTRAP_REFERENCE_CONFLICT");
  var start=Ns(calendar.GetSession(session).StartUtc);var physicalStart=Ns(physicalClock.GetUtcNow());
  if(requestedReplayStartNs<=0||requestedReplayStartNs>start||physicalStart-requestedReplayStartNs>TimeSpan.FromHours(24).Ticks*100)throw new InvalidDataException("IN04.LIVE.BOOTSTRAP_SOURCE_COVERAGE_UNAVAILABLE");
  var clock=new BootstrapClock();var bars=new FuturesTradeSessionBarAccumulator(calendar,new ContractSeriesResolver(),clock);
  FuturesEmaAccumulatorCheckpoint? emaState=null;FuturesAtrAccumulatorCheckpoint? atrState=null;
  if(seed is { Bars.IsDefaultOrEmpty:false }){ LiveBootstrapBarSeed.Validate(seed.Bars,currentContract,requestedReplayStartNs,calendar); foreach(var b in seed.Bars){emaState=FuturesEmaAccumulator.Apply(emaState,b).FuturesEmaCheckpoint;if(FuturesAtrWilderAccumulator.TryApply(b,14,atrState,out var result))atrState=result.Checkpoint;} }
  var prefix=ImmutableArray.CreateBuilder<LivePrefixTrade>();var cohorts=ImmutableArray.CreateBuilder<LivePrefixCohort>();
  var emas=ImmutableArray.CreateBuilder<FuturesEmaSourceObservation>();var atrs=ImmutableArray.CreateBuilder<FuturesAtrSourceObservation>();
  Guid epoch=Guid.Empty;var ownerEpoch=Guid.NewGuid();long sourceOrdinal=0,priorNs=0;var currentCohort=-1;EsDailyFrozenInputs? latest=null;
  await foreach(var item in actualReplay(token).WithCancellation(token).ConfigureAwait(false))
  {
   var source=item.Source;var trade=source.Price.Trade??throw new InvalidDataException("IN04.LIVE.BOOTSTRAP_TRADE_REQUIRED");
   var physicalNowNs=Ns(physicalClock.GetUtcNow());
   var conflict=source.Price.ContractId!=currentContract?"Contract":source.Price.PublisherId!=reference.PublisherId?"Publisher":
    source.Price.InstrumentId!=reference.InstrumentId?"Instrument":item.EventNs<requestedReplayStartNs?"BeforeRequestedReplay":
    item.EventNs<priorNs?"EventRegression":item.EventNs>physicalNowNs?"FutureEvent":item.ReceiveNs<item.EventNs?"ReceiveBeforeEvent":
    trade.StreamEpochId==Guid.Empty?"EmptyEpoch":trade.TradeOrdinal!=sourceOrdinal+1?"OrdinalGap":epoch!=Guid.Empty&&epoch!=trade.StreamEpochId?"EpochChanged":null;
   if(conflict is not null)throw new InvalidDataException($"IN04.LIVE.BOOTSTRAP_RAW_SOURCE_CONFLICT[{conflict}] eventNs={item.EventNs}; receiveNs={item.ReceiveNs}; priorEventNs={priorNs}; replayStartNs={requestedReplayStartNs}; physicalNowNs={physicalNowNs}; ordinal={trade.TradeOrdinal}; expectedOrdinal={sourceOrdinal+1}; wireSequence={trade.SourceSequence}; publisher={source.Price.PublisherId}; expectedPublisher={reference.PublisherId}; instrument={source.Price.InstrumentId}; expectedInstrument={reference.InstrumentId}; epochPresent={(trade.StreamEpochId!=Guid.Empty?1:0)}; epochMatches={(epoch==Guid.Empty||epoch==trade.StreamEpochId?1:0)}");
   epoch=trade.StreamEpochId;sourceOrdinal=trade.TradeOrdinal;priorNs=item.EventNs;clock.Advance(item.EventNs);
   foreach(var bar in bars.Accept(source))
   {
    if(bar.TimeFrame!=TimeFrameType.FiveMinutes||Ns(bar.IntervalStartUtc)<requestedReplayStartNs||!bar.IsComplete||!bar.IsValid)continue;
    var er=FuturesEmaAccumulator.Apply(emaState,bar);emaState=er.FuturesEmaCheckpoint;
    if(!FuturesAtrWilderAccumulator.TryApply(bar,14,atrState,out var ar))continue;atrState=ar.Checkpoint;
    if(er.FuturesEmaSignal is not{} e)continue;
    var a=FuturesAtrWilderSignalFactory.Create(new(currentContract,bar.ValueDate,TimeFrameType.FiveMinutes,14,TimeOnly.FromDateTime(bar.IntervalEndUtc.UtcDateTime)),bar,ar);
    e=e with{Metadata=e.Metadata with{CalculationVersion=BootstrapModel+"/"+e.Metadata.CalculationVersion}};a=a with{Metadata=a.Metadata! with{CalculationVersion=BootstrapModel+"/"+a.Metadata.CalculationVersion}};
    var published=clock.GetUtcNow();emas.Add(new(Guid.NewGuid(),0,e,bar,published.UtcDateTime,published,published,FuturesEmaSourceObservationKind.GeneratedCachePublication));
    atrs.Add(new(Guid.NewGuid(),0,a,bar.IntervalEndUtc,published.UtcDateTime,published.UtcDateTime,published,published));
    if(!e.IsWarm||!a.IsWarm||!a.Metadata.IsValid||a.AtrValue<=0)continue;
    var observation=new EsMorningFrozenObservation{SourceId=source.Id,EventTimestampNanoseconds=item.EventNs,Size=trade.LastSize,ContractVerified=true,TradeUsable=true,Ema20=e.Ema20,Ema50=e.Ema50,Ema200=e.Ema200,EmaBarEndUtc=bar.IntervalEndUtc.UtcDateTime,EmaPublishedAtUtc=published.UtcDateTime,EmaObservationId=bar.ObservationId.Value};
    latest=new(observation,new(currentContract,a.AtrValue,a.Metadata.MarketDataAsOfUtc.UtcDateTime,a.Metadata.CalculatedAtUtc.UtcDateTime,a.Metadata.SourceSequence),bar.ValueDate);
    cohorts.Add(new(latest,item.EventNs));currentCohort=cohorts.Count-1;
   }
   if(calendar.GetValueDate(trade.EventTimestamp)!=session)continue;
   // New isolated owner starts with its first causal warm cohort, not an asserted complete Globex prefix.
   if(currentCohort<0)continue;
   if(item.EventNs<start||source.Id==Guid.Empty)throw new InvalidDataException("IN04.LIVE.BOOTSTRAP_SESSION_SOURCE_CONFLICT");
   // Session-local isolated producer coordinates; original native wire sequence and exact ns remain separate.
   prefix.Add(new(prefix.Count+1,item.EventNs,item.ReceiveNs,trade.SourceSequence,trade.LastPrice,trade.LastSize,source.Id,currentCohort,prefix.Count==0));
  }
  if(prefix.Count==0||latest is null||latest.AtrValueDate!=session||!latest.Atr.IsUsableAt(currentContract,physicalClock.GetUtcNow().UtcDateTime))throw new InvalidDataException("IN04.LIVE.BOOTSTRAP_WARM_COHORT_UNAVAILABLE");
  var rthOpen=TimeZoneInfo.ConvertTimeToUtc(session.ToDateTime(new TimeOnly(9,30)),TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));
  if(prefix[0].EventNs>Ns(new DateTimeOffset(rthOpen)))throw new InvalidDataException("IN04.LIVE.BOOTSTRAP_NATIVE_OWNER_NOT_READY_BEFORE_RTH");
  return new(reference,ownerEpoch,prefix.ToImmutable(),cohorts.ToImmutable(),emas.ToImmutable(),atrs.ToImmutable(),latest)
   {Bootstrap=new(BootstrapModel,requestedReplayStartNs,prefix[0].EventNs,epoch,"New isolated owner at first causal warm observation; not complete Globex prefix or production resume. Historical bar seed: "+(seed?.Identity??"None"))};
 }
 static long Ns(DateTimeOffset time)=>checked((time.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);
 sealed class ContractSeriesResolver:IFuturesTradeSessionBarSeriesResolver{public MarketSeriesIdentity Resolve(string contract)=>MarketSeriesIdentity.ForContract(contract);}
 sealed class BootstrapClock:TimeProvider{long ns;public void Advance(long value)=>ns=value;public override DateTimeOffset GetUtcNow()=>DateTimeOffset.UnixEpoch.AddTicks(ns/100);}
}

