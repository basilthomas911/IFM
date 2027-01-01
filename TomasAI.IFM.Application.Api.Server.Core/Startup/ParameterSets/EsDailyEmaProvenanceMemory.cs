using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed record EsDailyEmaColdRequest(Guid EventId,long EventLogId,int Attempt);
/// <summary>Exact EMA-event facts only. Native serialized fingerprints and economic decisions remain untouched.</summary>
public sealed class EsDailyEmaProvenanceMemory(int capacity=4096):IFuturesEmaSourceObserver
{
 sealed record Entry(Guid EventId,long EventLogId,long AvailableNs,string PayloadHash,EsDailyIndicatorFacts Facts,string Contract,DateOnly Session);
 readonly object gate=new();readonly LinkedList<Entry> entries=[];readonly Dictionary<Guid,(long Log,int Attempts,DateTimeOffset Next)> pending=[];readonly HashSet<Guid> exhausted=[];
 public void Observe(FuturesEmaSourceObservation value)
 {
  if(capacity<1)throw new ArgumentOutOfRangeException(nameof(capacity));if(value.OriginalEventId==Guid.Empty)return;
  var signal=value.Signal;var metadata=signal.Metadata;var available=Ns(value.AvailableAtUtc);var flagsKnown=metadata.SchemaVersion>=1&&!string.IsNullOrWhiteSpace(metadata.CalculationVersion);
  var hash=Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize((signal,value.Observation))));
  var receipt=new EsDailySourceReceipt{EventId=Text(value.OriginalEventId.ToString("D")),LogId=value.OriginalEventLogId>0?Number(value.OriginalEventLogId,"eventLogId"):new(),SourceId=Text(value.Kind.ToString()),SourceVersion=Text("ExactEmaProvenance.v1/"+metadata.CalculationVersion),SourceEpoch=metadata.StreamEpochId==Guid.Empty?new():Text(metadata.StreamEpochId.ToString("D")),SourceOrdinal=Number(metadata.SourceSequence,"sequence"),EventNs=Time(metadata.MarketDataAsOfUtc),CalculatedNs=Time(metadata.CalculatedAtUtc),ObservedNs=value.OriginalReceivedOn.Kind==DateTimeKind.Utc?Time(new DateTimeOffset(value.OriginalReceivedOn)):new(),AvailableNs=Number(available),ClockDomain=Text("UTC"),PayloadSha256=Text(hash),KnownThroughNs=Time(value.Observation.IntervalEndUtc)};
  var facts=new EsDailyIndicatorFacts{Ema20=Decimal(signal.Ema20),Ema50=Decimal(signal.Ema50),Ema200=Decimal(signal.Ema200),Warm=flagsKnown?EsDailyField<EsDailyFlag>.Present(new(signal.IsWarm)):EsDailyField<EsDailyFlag>.Missing("Original source schema does not establish warmup flags."),Valid=flagsKnown?EsDailyField<EsDailyFlag>.Present(new(metadata.IsValid&&!signal.IsProvisional)) with{RawDiagnostic=$"OriginalMetadataValid={metadata.IsValid}; OriginalIsProvisional={signal.IsProvisional}"}:EsDailyField<EsDailyFlag>.Missing("Original source schema does not establish validity/finality flags."),CohortId=metadata.ObservationId.Value==Guid.Empty?new():Text(metadata.ObservationId.Value.ToString("D")),BarEndNs=Time(value.Observation.IntervalEndUtc),PublishedNs=value.PublishedAtUtc is {} published?Time(published):new(),AvailableNs=Number(available),CompletionPolicyId=Text("ExactCompletedEmaSource.v1"),EmaReceipt=EsDailyField<EsDailySourceReceipt>.Present(receipt)};
  lock(gate){entries.AddLast(new Entry(value.OriginalEventId,value.OriginalEventLogId,available,hash,facts,metadata.ContractId,metadata.ValueDate));while(entries.Count>capacity)entries.RemoveFirst();pending.Remove(value.OriginalEventId);exhausted.Remove(value.OriginalEventId);}
 }
 public EsDailyField<EsDailyIndicatorFacts> ReadObservation(string contract,DateOnly date,Guid observationId,long cut)
 {
  lock(gate){var known=entries.Where(e=>e.Contract==contract&&e.Session==date&&e.AvailableNs<=cut&&e.Facts.CohortId.Value==observationId.ToString("D")).OrderBy(e=>e.AvailableNs).ToArray();if(known.Length==0)return EsDailyField<EsDailyIndicatorFacts>.Missing("Exact original EMA observation not retained at cut.");var chosen=known[^1];if(known.Any(e=>e.PayloadHash!=chosen.PayloadHash))return new(){Status=EsDailyFieldStatus.SourceFault,Reason="Conflicting original EMA observation provenance."};return EsDailyField<EsDailyIndicatorFacts>.Present(chosen.Facts);}
 }
 public EsDailyField<EsDailyIndicatorFacts> Enrich(EsDailyField<EsDailyIndicatorFacts> original,long cut)
 {
  if(original.Value?.EmaReceipt.Value?.EventId.Value is not {} idText||!Guid.TryParse(idText,out var id)||id==Guid.Empty)return original;
  var logText=original.Value.EmaReceipt.Value.LogId.Value?.ExactText;long.TryParse(logText,CultureInfo.InvariantCulture,out var log);
  lock(gate){var known=entries.Where(e=>e.EventId==id&&e.AvailableNs<=cut).OrderBy(e=>e.AvailableNs).ToArray();if(known.Length==0){if(!entries.Any(e=>e.EventId==id)&&log>0&&!pending.ContainsKey(id)&&!exhausted.Contains(id)&&pending.Count<64)pending[id]=(log,0,DateTimeOffset.MinValue);return original;}
   var chosen=known[^1];if(known.Any(e=>e.PayloadHash!=chosen.PayloadHash)||log>0&&chosen.EventLogId>0&&log!=chosen.EventLogId)return original with{Status=EsDailyFieldStatus.SourceFault,Reason="Exact EMA-event provenance conflicts with retained source reference."};
   var o=original.Value;var p=chosen.Facts;var receipt=p.EmaReceipt.Value!;if(receipt.LogId.Status!=EsDailyFieldStatus.Present)receipt=receipt with{LogId=o.EmaReceipt.Value.LogId};
   return original with{Value=o with{Warm=p.Warm,Valid=p.Valid,CohortId=p.CohortId,AvailableNs=p.AvailableNs,CompletionPolicyId=p.CompletionPolicyId,EmaReceipt=EsDailyField<EsDailySourceReceipt>.Present(receipt)}};
  }
 }
 public ImmutableArray<EsDailyEmaColdRequest> TakeReady(DateTimeOffset now){lock(gate){var output=ImmutableArray.CreateBuilder<EsDailyEmaColdRequest>();foreach(var (id,state) in pending.ToArray()){if(state.Next>now)continue;if(state.Attempts>=3){pending.Remove(id);if(exhausted.Count>=64)exhausted.Remove(exhausted.First());exhausted.Add(id);continue;}pending[id]=(state.Log,state.Attempts+1,now.AddSeconds(30));output.Add(new(id,state.Log,state.Attempts+1));}return output.ToImmutable();}}
 static long Ns(DateTimeOffset value)=>checked((value.UtcTicks-DateTime.UnixEpoch.Ticks)*100);
 static EsDailyField<EsDailyNumber> Time(DateTimeOffset value){try{return Number(Ns(value));}catch(OverflowException){return new(){Status=EsDailyFieldStatus.SourceFault,RawDiagnostic=value.ToString("O"),Reason="Original timestamp out of nanosecond range."};}}
 static EsDailyField<EsDailyNumber> Decimal(decimal? value)=>value is {} number?EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Decimal,"points","OriginalEmaSignalDecimal",ExactText:number.ToString(CultureInfo.InvariantCulture))):new();
 static EsDailyField<string> Text(string value)=>EsDailyField<string>.Present(value);
 static EsDailyField<EsDailyNumber> Number(long value,string unit="nanoseconds")=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,unit,"ExactEmaProvenance.v1",ExactText:value.ToString(CultureInfo.InvariantCulture)));
}


