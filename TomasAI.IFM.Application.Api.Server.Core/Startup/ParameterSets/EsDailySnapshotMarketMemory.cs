using System.Collections.Immutable;
using System.Globalization;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Bounded immutable accepted-source history, independently published before an ITI cut. No owning reads during capture.</summary>
public sealed partial class EsDailySnapshotMarketMemory(int capacity=4096):IFuturesMarketSourceObserver
{
 sealed record Version(FuturesMarketSourceObservation Source,long AvailableNs,EsDailyMarketFacts Facts);
 readonly object gate=new();readonly LinkedList<Version> versions=[];long evictions;
 public long Evictions=>Interlocked.Read(ref evictions);
 public int RetainedPublications{get{lock(gate)return versions.Count+indicatorVersions.Count;}}
 void Trim(){while(versions.Count+indicatorVersions.Count>capacity){
  // A quote burst must not retire a contract's current five-minute cohort before the next publication.
  // Older cohorts remain ordinary bounded history; historical lookup never falls back to a protected head.
  var retired=indicatorVersions.First;while(retired is not null&&ReferenceEquals(latestIndicator.GetValueOrDefault(retired.Value.Contract),retired.Value))retired=retired.Next;
  if(retired is not null&&(versions.First is null||retired.Value.AvailableNs<versions.First.Value.AvailableNs))RemoveIndicator(retired);
  else if(versions.Count>1||indicatorVersions.Count==0)versions.RemoveFirst();
  else if(retired is not null)RemoveIndicator(retired);
  else if(indicatorVersions.First is {} oldest)RemoveIndicator(oldest); // Capacity cannot retain every contract head plus one quote.
  else versions.RemoveFirst();
  Interlocked.Increment(ref evictions);
 }}
 void RemoveIndicator(LinkedListNode<IndicatorVersion> node){if(ReferenceEquals(latestIndicator.GetValueOrDefault(node.Value.Contract),node.Value))latestIndicator.Remove(node.Value.Contract);indicatorVersions.Remove(node);}
 public void Observe(FuturesMarketSourceObservation observation)
 {
  if(capacity<1)throw new ArgumentOutOfRangeException(nameof(capacity));
  var at=Ns(observation.AvailableAtUtc);var observed=Ns(observation.ObservedAtUtc);
  var feed=new EsDailySourceReceipt{SourceId=Text(observation.SourceId),SourceEpoch=Text(observation.Generation),SourceVersion=Text(observation.SourceVersion),SourceOrdinal=Number(observation.PublicationSequence,"sequence"),ObservedNs=Number(observed),AvailableNs=Number(at),ClockDomain=Text("UTC"),PayloadSha256=observation.OriginalPayloadSha256 is {} hash?Text(hash):new(),EventId=observation.OriginalEventId is {} id?Text(id.ToString("D")):new()};
  var facts=new EsDailyMarketFacts{FeedGeneration=Text(observation.Generation),
   FeedHealthy=observation.HealthObserved?EsDailyField<EsDailyFlag>.Present(new(observation.Health.Running&&observation.Health.Healthy)):Unavailable<EsDailyFlag>("This accepted source publication contains no observed feed-health state."),
   FeedReceipt=observation.HealthObserved?EsDailyField<EsDailySourceReceipt>.Present(feed):Unavailable<EsDailySourceReceipt>("No feed-health receipt was supplied by the source owner.")};
  if(observation.CurrentPrice is {} price){
   if(price.Quote is {} q){var receipt=feed with{SourceId=Text("AcceptedFuturesQuote"),SourceOrdinal=Number(q.SourceSequence,"sequence"),EventNs=Time(q.EventTimestamp),ObservedNs=Time(q.ReceiveTimestamp)};facts=facts with{Bid=q.BidPrice is {} bid?Decimal(bid):Unavailable<EsDailyNumber>("Original bid unavailable."),Ask=q.AskPrice is {} ask?Decimal(ask):Unavailable<EsDailyNumber>("Original ask unavailable."),BidSize=Decimal(q.BidSize,"contracts"),AskSize=Decimal(q.AskSize,"contracts"),Spread=q.BidPrice is {} b&&q.AskPrice is {} a?Decimal(a-b):new(),QuoteReceipt=EsDailyField<EsDailySourceReceipt>.Present(receipt)};}
   else facts=facts with{Bid=Unavailable<EsDailyNumber>("Accepted publication has no quote."),Ask=Unavailable<EsDailyNumber>("Accepted publication has no quote."),QuoteReceipt=Unavailable<EsDailySourceReceipt>("Accepted publication has no quote.")};
   if(price.Trade is {} t){var receipt=feed with{SourceId=Text("AcceptedFuturesTrade"),SourceOrdinal=Number(t.SourceSequence,"sequence"),EventNs=Time(t.EventTimestamp),ObservedNs=Time(t.ReceiveTimestamp)};facts=facts with{LastTrade=Decimal(t.LastPrice),LastTradeSize=Decimal(t.LastSize,"contracts"),TradeReceipt=EsDailyField<EsDailySourceReceipt>.Present(receipt)};}
   else facts=facts with{LastTrade=Unavailable<EsDailyNumber>("Accepted publication has no trade."),TradeReceipt=Unavailable<EsDailySourceReceipt>("Accepted publication has no trade.")};
  }
  lock(gate){versions.AddLast(new Version(observation,at,facts));Trim();}
 }
 public EsDailySnapshotAuxiliaryPublication? Read(EsDailySnapshotCaptureTrigger trigger,string contract,DateOnly date,long cut)
 {
  lock(gate){var available=versions.Where(v=>v.Source.ContractId==contract&&(v.Source.ValueDate is null||v.Source.ValueDate==date)&&v.AvailableNs<=cut).OrderBy(v=>v.AvailableNs).ToArray();var indicators=ReadIndicators(contract,date,cut);if(available.Length==0&&indicators is null)return null;
   var latest=available.LastOrDefault();var feed=available.LastOrDefault(v=>v.Source.HealthObserved&&v.Source.Generation==latest?.Source.Generation);var price=available.LastOrDefault(v=>v.Source.CurrentPrice is not null);var market=price?.Facts??new();
   if(price is not null&&latest is not null&&price.Source.Generation!=latest.Source.Generation)market=new(){Bid=Unavailable<EsDailyNumber>("Quote belongs to a prior feed generation."),Ask=Unavailable<EsDailyNumber>("Quote belongs to a prior feed generation."),QuoteReceipt=Unavailable<EsDailySourceReceipt>("Quote belongs to a prior feed generation."),LastTrade=Unavailable<EsDailyNumber>("Trade belongs to a prior feed generation."),TradeReceipt=Unavailable<EsDailySourceReceipt>("Trade belongs to a prior feed generation.")};
   if(latest is not null)market=EsDailySnapshotMarketFactsMerge.Apply(EsDailyField<EsDailyMarketFacts>.Present(market),EsDailyField<EsDailyMarketFacts>.Present(new(){FeedGeneration=latest.Facts.FeedGeneration,
    FeedHealthy=feed?.Facts.FeedHealthy??Unavailable<EsDailyFlag>("No observed feed-health state exists for this source generation at the capture cut."),
    FeedReceipt=feed?.Facts.FeedReceipt??Unavailable<EsDailySourceReceipt>("No feed-health receipt exists for this source generation at the capture cut.")})).Value!;
   if(indicators is not null)market=market with{CurrentIndicators=EsDailyField<EsDailyIndicatorFacts>.Present(indicators.Facts)};
   return new(trigger.Namespace,trigger.EvaluationScopeId,contract,date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),"AcceptedApiHostMarketSources.v1",Math.Max(latest?.AvailableNs??0,indicators?.AvailableNs??0),0,Enum.GetValues<EsDailyStrategyCode>().ToImmutableDictionary(c=>c,c=>new EsDailySnapshotAuxiliaryTarget{Market=EsDailyField<EsDailyMarketFacts>.Present(market)}));
  }
 }
 /// <summary>Linear as-of selection with no sorting or temporary source arrays. A separate health scan preserves
 /// the existing generation semantics even if source publications arrive out of availability order.</summary>
 public EsDailySnapshotAuxiliaryPublication? ReadRuntime(EsDailySnapshotCaptureTrigger trigger,string contract,DateOnly date,long cut)
 {
  lock(gate){
   Version? latest=null,price=null,feed=null;IndicatorVersion? indicators=null;
   foreach(var v in versions){if(v.Source.ContractId!=contract||v.Source.ValueDate is{} session&&session!=date||v.AvailableNs>cut)continue;
    if(latest is null||v.AvailableNs>=latest.AvailableNs)latest=v;
    if(v.Source.CurrentPrice is not null&&(price is null||v.AvailableNs>=price.AvailableNs))price=v;
   }
   foreach(var v in indicatorVersions)if(v.Contract==contract&&v.Session==date&&v.AvailableNs<=cut&&(indicators is null||v.AvailableNs>=indicators.AvailableNs))indicators=v;
   if(latest is null&&indicators is null)return null;
   if(latest is not null)foreach(var v in versions)if(v.Source.ContractId==contract&&(v.Source.ValueDate is null||v.Source.ValueDate==date)&&v.AvailableNs<=cut&&v.Source.HealthObserved&&v.Source.Generation==latest.Source.Generation&&(feed is null||v.AvailableNs>=feed.AvailableNs))feed=v;
   var market=price?.Facts??new();
   if(price is not null&&latest is not null&&price.Source.Generation!=latest.Source.Generation)market=new(){Bid=Unavailable<EsDailyNumber>("Quote belongs to a prior feed generation."),Ask=Unavailable<EsDailyNumber>("Quote belongs to a prior feed generation."),QuoteReceipt=Unavailable<EsDailySourceReceipt>("Quote belongs to a prior feed generation."),LastTrade=Unavailable<EsDailyNumber>("Trade belongs to a prior feed generation."),TradeReceipt=Unavailable<EsDailySourceReceipt>("Trade belongs to a prior feed generation.")};
   if(latest is not null)market=EsDailySnapshotMarketFactsMerge.Apply(EsDailyField<EsDailyMarketFacts>.Present(market),EsDailyField<EsDailyMarketFacts>.Present(new(){FeedGeneration=latest.Facts.FeedGeneration,FeedHealthy=feed?.Facts.FeedHealthy??Unavailable<EsDailyFlag>("No observed feed-health state exists for this source generation at the capture cut."),FeedReceipt=feed?.Facts.FeedReceipt??Unavailable<EsDailySourceReceipt>("No feed-health receipt exists for this source generation at the capture cut.")})).Value!;
   if(indicators is not null)market=market with{CurrentIndicators=EsDailyField<EsDailyIndicatorFacts>.Present(indicators.Facts)};
   return new(trigger.Namespace,trigger.EvaluationScopeId,contract,date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),"AcceptedApiHostMarketSources.v1",Math.Max(latest?.AvailableNs??0,indicators?.AvailableNs??0),0,Enum.GetValues<EsDailyStrategyCode>().ToImmutableDictionary(c=>c,c=>new EsDailySnapshotAuxiliaryTarget{Market=EsDailyField<EsDailyMarketFacts>.Present(market)}));
  }
 }
 static long Ns(DateTimeOffset value)=>checked((value.UtcTicks-DateTime.UnixEpoch.Ticks)*100);
 static EsDailyField<string> Text(string value)=>EsDailyField<string>.Present(value);
 static EsDailyField<EsDailyNumber> Number(long value,string unit="nanoseconds")=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,unit,"AcceptedApiHostSource.v1",ExactText:value.ToString(CultureInfo.InvariantCulture)));
 static EsDailyField<EsDailyNumber> Decimal(decimal value,string unit="points")=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Decimal,unit,"AcceptedApiHostSource.v1",ExactText:value.ToString(CultureInfo.InvariantCulture)));
 static EsDailyField<T> Unavailable<T>(string reason)where T:class=>new(){Status=EsDailyFieldStatus.NotAvailableAtCapture,Reason=reason};
}


