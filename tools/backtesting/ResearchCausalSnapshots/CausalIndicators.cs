using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesEmaSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace Ifm.ResearchCausalSnapshots;
/// <summary>Explicit historical completed-bar+one-second model over actual normal EMA/ATR accumulators.
/// Numeric evidence only. The generated normal bar ID is a deterministic calculation identity, not a market receipt.</summary>
public sealed class CausalIndicators(string contract)
{
 const long Second=1000000000;readonly Queue<EsDailyArchiveBar> pending=[];
 FuturesEmaAccumulatorCheckpoint? ema;FuturesAtrAccumulatorCheckpoint? atr,atr10;decimal? atrValue;long end;
 bool hasForming;long formingStart,formingEnd,formingLast;decimal formingOpen,formingHigh,formingLow,formingClose;
 EsDailyIndicatorEvidence? ready,nativeReady;CausalIndicatorCohort? readyCohort;TomasAI.IFM.Application.Backtesting.Research.Runner.HistoricalIndicatorPresence? readyPresence;
 static readonly TomasAI.IFM.Application.Backtesting.Research.Runner.HistoricalIndicatorPresence MissingPresence=new(false,false,false,false);
 public int BarsApplied{get;private set;}
 static readonly TimeZoneInfo Eastern=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
 static Guid Id(string value)=>new(SHA256.HashData(Encoding.UTF8.GetBytes(value)).AsSpan(0,16));
 public static DateTime Utc(long ns)=>DateTime.UnixEpoch.AddTicks(ns/100);
 public static long Ns(string iso){var utc=DateTimeOffset.Parse(iso,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal).UtcDateTime;return checked((utc.Ticks-DateTime.UnixEpoch.Ticks)*100);}
 public void Warm(EsDailyArchiveBar bar,long firstTradeNs){if(bar.EndNs>firstTradeNs)throw new InvalidDataException("RESEARCH.CAUSAL.FUTURE_WARMUP");Apply(bar);}
 public EsDailyIndicatorEvidence? Observe(long ns,decimal price)
 {
  var bucket=ns/(300*Second)*(300*Second);
  if(hasForming&&formingStart!=bucket){pending.Enqueue(new(formingStart,formingEnd,formingOpen,formingHigh,formingLow,formingClose,formingLast));hasForming=false;}
  if(!hasForming){formingStart=bucket;formingEnd=bucket+300*Second;formingOpen=formingHigh=formingLow=formingClose=price;hasForming=true;}else{formingHigh=Math.Max(formingHigh,price);formingLow=Math.Min(formingLow,price);formingClose=price;}formingLast=ns;
  while(pending.TryPeek(out var bar)&&bar.EndNs+Second<=ns)Apply(pending.Dequeue());
  return NativeAt(ns);
 }
 public EsDailyIndicatorEvidence? At(long ns)
 {
  var expected=(ns-Second)/(300*Second)*(300*Second);
  return end==expected&&atrValue>0&&ema?.Ema20 is{} e20&&ema.Ema50 is{} e50&&ema.Ema200 is{} e200
   ?ready??=new(){BarEndNs=end,PublishedNs=end+Second,Ema20=(double)e20,Ema50=(double)e50,Ema200=(double)e200,Atr14=(double)atrValue.Value}:null;
 }
 // Partial numerical carrier is only consumed together with explicit nullable-checkpoint presence.
 public EsDailyIndicatorEvidence? NativeAt(long ns){var expected=(ns-Second)/(300*Second)*(300*Second);return end==expected&&atrValue>0?nativeReady??=new(){BarEndNs=end,PublishedNs=end+Second,Ema20=(double)(ema?.Ema20??0),Ema50=(double)(ema?.Ema50??0),Ema200=(double)(ema?.Ema200??0),Atr14=(double)atrValue.Value}:null;}
 public TomasAI.IFM.Application.Backtesting.Research.Runner.HistoricalIndicatorPresence PresenceAt(long ns){var current=end==(ns-Second)/(300*Second)*(300*Second);return current?readyPresence??=new(ema?.Ema20 is not null,ema?.Ema50 is not null,ema?.Ema200 is not null,atrValue>0):MissingPresence;}
 public CausalIndicatorCohort? CohortAt(long ns)
 {var numeric=NativeAt(ns);return numeric is null||ema is null||atr is null||atr10?.CurrentAtr is null?null:readyCohort??=new(numeric,ema,atr,atr10,end+Second,"Declared.CompletedBarPlusOneSecond.PublicationAvailability.v1");}
 public void Apply(EsDailyArchiveBar bar)
 {
  ready=null;nativeReady=null;readyCohort=null;readyPresence=null;if(bar.EndNs-bar.StartNs!=300*Second||bar.High<bar.Low||bar.Close>bar.High||bar.Close<bar.Low||bar.LastTradeNs<bar.StartNs||bar.LastTradeNs>=bar.EndNs||bar.StartNs<end)throw new InvalidDataException("RESEARCH.CAUSAL.INVALID_BAR");
  if(end!=0&&bar.StartNs!=end&&!ScheduledBreak(end,bar.StartNs)){ema=null;atr=null;atr10=null;atrValue=null;}
  var observation=new FuturesTradeSessionBarReadModel{ContractId=contract,TimeFrame=TimeFrameType.FiveMinutes,ObservationId=new(Id($"{contract}|5|{bar.StartNs}")),IntervalStartUtc=Utc(bar.StartNs),IntervalEndUtc=Utc(bar.EndNs),CalculatedAtUtc=Utc(bar.EndNs+Second),FirstMarketEventUtc=Utc(bar.StartNs),LastMarketEventUtc=Utc(bar.LastTradeNs),Open=bar.Open,High=bar.High,Low=bar.Low,Close=bar.Close,IsComplete=true,IsValid=true,LastSourceSequence=bar.EndNs};
  ema=FuturesEmaAccumulator.Apply(ema,observation).FuturesEmaCheckpoint;
  if(FuturesAtrWilderAccumulator.TryApply(observation,14,atr,out var result)){atr=result.Checkpoint;atrValue=result.AtrValue;}if(FuturesAtrWilderAccumulator.TryApply(observation,10,atr10,out var stopResult))atr10=stopResult.Checkpoint;end=bar.EndNs;BarsApplied++;
 }
 static bool ScheduledBreak(long beforeNs,long afterNs)
 {
  var before=TimeZoneInfo.ConvertTimeFromUtc(Utc(beforeNs),Eastern);var after=TimeZoneInfo.ConvertTimeFromUtc(Utc(afterNs),Eastern);
  if(before.TimeOfDay!=TimeSpan.FromHours(17)||after.TimeOfDay!=TimeSpan.FromHours(18))return false;
  return before.Date==after.Date&&before.DayOfWeek is not(DayOfWeek.Friday or DayOfWeek.Saturday or DayOfWeek.Sunday)||before.DayOfWeek==DayOfWeek.Friday&&after.DayOfWeek==DayOfWeek.Sunday&&after.Date==before.Date.AddDays(2);
 }
}

/// <summary>Actual causal calculation checkpoints; modeled availability, no historical publication or readiness claim.</summary>
public sealed record CausalIndicatorCohort(EsDailyIndicatorEvidence Numeric,FuturesEmaAccumulatorCheckpoint Ema,FuturesAtrAccumulatorCheckpoint Atr14,FuturesAtrAccumulatorCheckpoint Atr10,long AvailableNs,string AvailabilityModel);
