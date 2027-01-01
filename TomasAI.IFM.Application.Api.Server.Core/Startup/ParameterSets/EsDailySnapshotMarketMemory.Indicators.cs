using System.Globalization;
using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed partial class EsDailySnapshotMarketMemory:IFuturesAtrSourceObserver
{
 sealed record IndicatorVersion(string Contract,DateOnly Session,long AvailableNs,EsDailyIndicatorFacts Facts);
 readonly LinkedList<IndicatorVersion> indicatorVersions=[];
 readonly Dictionary<string,IndicatorVersion> latestIndicator=new(StringComparer.Ordinal);
 public void Observe(FuturesAtrSourceObservation observation)
 {
  var signal=observation.Signal;
  // Technical schema/workload mapping, not formula validity or warmup admission.
  if(signal.TimePeriod!=TimeFrameType.FiveMinutes||signal.PeriodLength!=14)return;
  var metadata=signal.Metadata;var knownFlags=metadata is {SchemaVersion:>=1}&&!string.IsNullOrWhiteSpace(metadata.CalculationVersion);var available=Ns(observation.AvailableAtUtc);
  var receipt=new EsDailySourceReceipt{SourceId=Text("FuturesAtrSignalGeneratedEvent.CachePublication"),SourceVersion=metadata is null?new():Text(metadata.CalculationVersion),EventId=observation.OriginalEventId==Guid.Empty?new():Text(observation.OriginalEventId.ToString("D")),LogId=observation.OriginalEventLogId>0?Number(observation.OriginalEventLogId,"eventLogId"):new(),
   SourceEpoch=metadata is null||metadata.StreamEpochId==Guid.Empty?new():Text(metadata.StreamEpochId.ToString("D")),SourceOrdinal=metadata is null?new():Number(metadata.SourceSequence,"sequence"),EventNs=metadata is null?new():Time(metadata.MarketDataAsOfUtc),CalculatedNs=metadata is null?new():Time(metadata.CalculatedAtUtc),AvailableNs=Number(available),ObservedNs=UtcTime(observation.OriginalReceivedOn),ClockDomain=Text("UTC"),PayloadSha256=Text(Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize(signal))))};
  var facts=new EsDailyIndicatorFacts{Atr14=EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Float64,"points","OriginalWilderAtr14",BitsHex:BitConverter.DoubleToUInt64Bits(signal.AtrValue).ToString("x16",CultureInfo.InvariantCulture))),
   CohortId=metadata is null||metadata.ObservationId.Value==Guid.Empty?new():Text(metadata.ObservationId.Value.ToString("D")),IntervalNs=Number(300_000_000_000),BarEndNs=observation.OriginalBarEndUtc is {} end?Time(end):new(),PublishedNs=Time(observation.PublishedAtUtc),AvailableNs=Number(available),ObservedNs=UtcTime(observation.OriginalReceivedOn),Warm=knownFlags?EsDailyField<EsDailyFlag>.Present(new(signal.IsWarm)):new(),Valid=knownFlags?EsDailyField<EsDailyFlag>.Present(new(metadata!.IsValid)):new(),CompletionPolicyId=Text(EsDailyCompletedCohortPolicy.Version),AtrReceipt=EsDailyField<EsDailySourceReceipt>.Present(receipt)};
  lock(gate){var publication=new IndicatorVersion(signal.ContractId,signal.ValueDate,available,facts);indicatorVersions.AddLast(publication);latestIndicator[signal.ContractId]=publication;Trim();}
 }
 IndicatorVersion? ReadIndicators(string contract,DateOnly date,long cut)=>indicatorVersions.Where(v=>v.Contract==contract&&v.Session==date&&v.AvailableNs<=cut).OrderBy(v=>v.AvailableNs).LastOrDefault();
 /// <summary>Exact source sequence lookup only; no latest-cohort substitution for a native DC.</summary>
 public EsDailyField<EsDailyIndicatorFacts> ReadOriginalAtr(string contract,DateOnly date,long sequence,long cut)
 {
  lock(gate){
   var matches=indicatorVersions.Where(v=>v.Contract==contract&&v.Session==date&&v.AvailableNs<=cut&&v.Facts.AtrReceipt.Value?.SourceOrdinal.Value?.ExactText==sequence.ToString(CultureInfo.InvariantCulture)).ToArray();
   if(matches.Length==0)return EsDailyField<EsDailyIndicatorFacts>.Missing("Exact original ATR source sequence is not retained at this knowledge cut.");
   var identities=matches.Select(v=>(v.Facts.AtrReceipt.Value?.PayloadSha256.Value,v.Facts.AtrReceipt.Value?.EventId.Value,v.Facts.AtrReceipt.Value?.SourceEpoch.Value)).Distinct().Count();
   if(identities!=1)return new(){Status=EsDailyFieldStatus.SourceFault,Reason="ATR source sequence is ambiguous across original payload, epoch or event identity."};
   return EsDailyField<EsDailyIndicatorFacts>.Present(matches.OrderBy(v=>v.AvailableNs).First().Facts);
  }
 }
 static EsDailyField<EsDailyNumber> Time(DateTimeOffset time){try{return Number(Ns(time));}catch(OverflowException){return new(){Status=EsDailyFieldStatus.SourceFault,Reason="Original timestamp cannot be represented in nanoseconds.",RawDiagnostic=time.ToString("O")};}}
 static EsDailyField<EsDailyNumber> UtcTime(DateTime time)=>time.Kind==DateTimeKind.Utc?Time(new DateTimeOffset(time)):new(){Status=EsDailyFieldStatus.NotCaptured,Reason="Original DateTime UTC kind unavailable.",RawDiagnostic=time.ToString("O")+"/"+time.Kind};
}

