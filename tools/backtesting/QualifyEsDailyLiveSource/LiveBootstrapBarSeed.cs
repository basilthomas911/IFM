using System.Collections.Immutable;
using Microsoft.Extensions.Configuration;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
namespace IFM.Qualification.EsDailyLiveSource;
/// <summary>Historical facts only: this identity grants no current-session workflow admission.</summary>
public sealed record LiveBootstrapHistoricalBars(string Version,string Contract,string RawSymbol,ushort PublisherId,uint InstrumentId,
 string OriginalReferenceIdentity,DateTimeOffset CapturedAtUtc,string SourceIdentity,ImmutableArray<FuturesTradeSessionBarReadModel> Bars)
{public const string CurrentVersion="IN04.HistoricalCompletedFiveMinuteBars.v1";}
/// <summary>Cold factual seed only. Expired admission is never reused; only pinned completed bars before new replay.</summary>
public sealed record LiveBootstrapBarSeed(ImmutableArray<FuturesTradeSessionBarReadModel> Bars,string Identity)
{
 public static LiveBootstrapBarSeed Read(IConfiguration configuration,LiveCurrentInstrumentReference current,long replayStartNs,IMarketSessionCalendar calendar,TimeProvider? clock=null)
 {
  var historicalPath=configuration["IN04:BootstrapHistoricalBarsPath"];var historicalSha=configuration["IN04:BootstrapHistoricalBarsSha256"];
  var path=configuration["IN04:BootstrapSeedManifestPath"];var sha=configuration["IN04:BootstrapSeedManifestSha256"];
  if(!string.IsNullOrWhiteSpace(historicalPath)||!string.IsNullOrWhiteSpace(historicalSha)){
   if(!string.IsNullOrWhiteSpace(path)||!string.IsNullOrWhiteSpace(sha))throw new InvalidDataException("IN04.LIVE.BOOTSTRAP_SEED_AMBIGUOUS");
   if(string.IsNullOrWhiteSpace(historicalPath)||string.IsNullOrWhiteSpace(historicalSha))throw new InvalidDataException("IN04.LIVE.BOOTSTRAP_HISTORICAL_PIN_REQUIRED");
   var historical=LivePreparedSession.Read<LiveBootstrapHistoricalBars>(new(historicalPath,historicalSha,"PinnedHistoricalOnly","CompletedFiveMinuteBars"));
   if(historical.Version!=LiveBootstrapHistoricalBars.CurrentVersion||historical.Contract!=current.Contract||historical.RawSymbol!=current.RawSymbol||historical.PublisherId!=current.PublisherId||historical.InstrumentId!=current.InstrumentId||historical.OriginalReferenceIdentity!=current.OriginalIdentity||string.IsNullOrWhiteSpace(historical.SourceIdentity)||historical.CapturedAtUtc.Offset!=TimeSpan.Zero||historical.CapturedAtUtc>(clock??TimeProvider.System).GetUtcNow()||historical.Bars.IsDefaultOrEmpty||historical.Bars.Length>10000||historical.Bars.Any(b=>b.CalculatedAtUtc>historical.CapturedAtUtc))throw new InvalidDataException("IN04.LIVE.BOOTSTRAP_HISTORICAL_IDENTITY_CONFLICT");
   var historicalBars=historical.Bars.Where(b=>Ns(b.IntervalEndUtc)<=replayStartNs).ToImmutableArray();Validate(historicalBars,current.Contract,replayStartNs,calendar);
   return new(historicalBars,"PinnedHistoricalOnly/"+historicalSha.ToLowerInvariant()+"/"+historical.SourceIdentity);
  }
  if(string.IsNullOrWhiteSpace(path)&&string.IsNullOrWhiteSpace(sha))return new([],"None");
  if(string.IsNullOrWhiteSpace(path)||string.IsNullOrWhiteSpace(sha))throw new InvalidDataException("IN04.LIVE.BOOTSTRAP_SEED_PIN_REQUIRED");
  var manifest=LivePreparedSession.Read<LiveSessionPreparationManifest>(new(path,sha,"PinnedHistoricalSeedOnly","HistoricalFiveMinuteBars"));
  if(manifest.Version!=LivePreparedSession.Version||manifest.Contract!=current.Contract||manifest.RawSymbol!=current.RawSymbol||manifest.PublisherId!=current.PublisherId||manifest.InstrumentId!=current.InstrumentId||manifest.SessionDate!=current.SessionDate||manifest.EmaPublications.IsDefaultOrEmpty||manifest.EmaPublications.Length>10000)throw new InvalidDataException("IN04.LIVE.BOOTSTRAP_SEED_IDENTITY_CONFLICT");
  var reference=LivePreparedSession.Read<LiveCurrentInstrumentReference>(manifest.CurrentReference);
  if(reference.Contract!=current.Contract||reference.RawSymbol!=current.RawSymbol||reference.PublisherId!=current.PublisherId||reference.InstrumentId!=current.InstrumentId||reference.OriginalIdentity!=current.OriginalIdentity)throw new InvalidDataException("IN04.LIVE.BOOTSTRAP_SEED_REFERENCE_CONFLICT");
  var bars=manifest.EmaPublications.Select(LivePreparedSession.Read<FuturesEmaSourceObservation>).Select(x=>x.Observation).Where(x=>Ns(x.IntervalEndUtc)<=replayStartNs).ToImmutableArray();
  Validate(bars,current.Contract,replayStartNs,calendar);
  return new(bars,"PinnedHistoricalBars/"+sha.ToLowerInvariant());
 }
 public static void Validate(ImmutableArray<FuturesTradeSessionBarReadModel> bars,string contract,long replayStartNs,IMarketSessionCalendar calendar)
 {
  if(bars.IsDefaultOrEmpty)throw new InvalidDataException("IN04.LIVE.BOOTSTRAP_SEED_NO_PRIOR_BARS");
  FuturesTradeSessionBarReadModel? prior=null;var identities=new HashSet<Guid>();
  foreach(var b in bars){
   if(!calendar.IsTradingDate(b.ValueDate)||b.IntervalStartUtc.Offset!=TimeSpan.Zero||b.IntervalEndUtc.Offset!=TimeSpan.Zero)throw new InvalidDataException("IN04.LIVE.BOOTSTRAP_SEED_BAR_IDENTITY_OR_SESSION_CONFLICT");
   var session=calendar.GetSession(b.ValueDate);if(!identities.Add(b.ObservationId.Value)||calendar.GetValueDate(b.IntervalStartUtc)!=b.ValueDate||b.IntervalStartUtc<session.StartUtc||b.IntervalEndUtc>session.EndUtc||(b.IntervalStartUtc-session.StartUtc).Ticks%TimeSpan.FromMinutes(5).Ticks!=0||b.FirstMarketEventUtc<b.IntervalStartUtc||b.LastMarketEventUtc>=b.IntervalEndUtc||b.LastMarketEventUtc<b.FirstMarketEventUtc)throw new InvalidDataException("IN04.LIVE.BOOTSTRAP_SEED_BAR_IDENTITY_OR_SESSION_CONFLICT");
   if(b.ContractId!=contract||b.TimeFrame!=TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.FiveMinutes||!b.IsComplete||!b.IsValid||b.IntervalEndUtc-b.IntervalStartUtc!=TimeSpan.FromMinutes(5)||b.CalculatedAtUtc<b.IntervalEndUtc||Ns(b.IntervalEndUtc)>replayStartNs||b.High<b.Low||b.Close>b.High||b.Close<b.Low||b.Open>b.High||b.Open<b.Low||b.ObservationId.Value==Guid.Empty)throw new InvalidDataException("IN04.LIVE.BOOTSTRAP_SEED_BAR_INVALID");
   if(prior is not null&&prior.IntervalEndUtc!=b.IntervalStartUtc&&!IsScheduledClosedSpan(prior.IntervalEndUtc,b.IntervalStartUtc,calendar))throw new InvalidDataException("IN04.LIVE.BOOTSTRAP_SEED_BAR_GAP");
   prior=b;
  }
  var boundary=DateTimeOffset.UnixEpoch.AddTicks(replayStartNs/100);
  if(Ns(bars[^1].IntervalEndUtc)!=replayStartNs&&!IsScheduledClosedSpan(bars[^1].IntervalEndUtc,boundary,calendar))throw new InvalidDataException("IN04.LIVE.BOOTSTRAP_SEED_REPLAY_GAP");
 }
 // A missing open-market interval is never bridged. Only an actual session close through
 // its immediately following calendar-qualified opening (or a point inside that closure) is allowed.
 public static bool IsScheduledClosedSpan(DateTimeOffset from,DateTimeOffset to,IMarketSessionCalendar calendar)
 {
  if(from.Offset!=TimeSpan.Zero||to.Offset!=TimeSpan.Zero||to<=from||to-from>TimeSpan.FromDays(14))return false;
  var priorDate=calendar.GetValueDate(from.AddTicks(-1));
  if(!calendar.IsTradingDate(priorDate)||calendar.GetSession(priorDate).EndUtc!=from)return false;
  for(var date=priorDate.AddDays(1);date<=priorDate.AddDays(14);date=date.AddDays(1)){
   if(!calendar.IsTradingDate(date))continue;
   var next=calendar.GetSession(date);return next.StartUtc>=from&&to<=next.StartUtc;
  }
  return false;
 }
 static long Ns(DateTimeOffset x)=>checked((x.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);
}

