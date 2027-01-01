using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Runtime.CompilerServices;
using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.MarketCondition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Independent factual calendar publication; no Clear/Blocked or blackout decision and no owning I/O.</summary>
public static class EsDailySnapshotCalendarPublication
{
 public const string PayloadKey="ES.Daily.CalendarSourcePayload.v1";
 sealed record RuntimeEntry(MarketConditionPreparedCalendarFacts Facts,EsDailySnapshotAuxiliaryTarget Target);
 sealed class RuntimeCache
 {
  public readonly object Gate=new();
  public ImmutableDictionary<(DateOnly From,DateOnly To,int Before,int After),ImmutableArray<RuntimeEntry>> Entries=ImmutableDictionary<(DateOnly,DateOnly,int,int),ImmutableArray<RuntimeEntry>>.Empty;
 }
 static readonly ConditionalWeakTable<MarketConditionCalendarFactsCache,RuntimeCache> RuntimeCaches=new();
 /// <summary>Background owner only: freeze the full source payload once per published calendar version.</summary>
 public static bool PrimeRuntime(MarketConditionCalendarFactsCache cache,MarketConditionEventRiskConfiguration configuration,DateTime sourceAtUtc,DateTime knowledgeCutUtc,EsDailyCanonicalLimits limits)
 {
  TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime.EsDailyRuntimeHotPathScope.RequireBoundary("Calendar.PrimeRuntime");
  if(!cache.TryReadRuntime(configuration,sourceAtUtc,knowledgeCutUtc,out var facts)||facts is null)return false;
  var state=RuntimeCaches.GetValue(cache,_=>new());
  var key=(facts.FromDate,facts.ToDate,facts.CollectionBeforeMinutes,facts.CollectionAfterMinutes);
  lock(state.Gate)
  {
   var versions=state.Entries.GetValueOrDefault(key,[]);
   if(versions.Any(v=>ReferenceEquals(v.Facts,facts)))return true;
   var prepared=new RuntimeEntry(facts,Create(facts,limits));
   var entries=state.Entries;
   if(!entries.ContainsKey(key)&&entries.Count>=4)entries=entries.Remove(entries.Keys.First());
   Volatile.Write(ref state.Entries,entries.SetItem(key,versions.Append(prepared).TakeLast(8).ToImmutableArray()));return true;
  }
 }
 /// <summary>Reads only previously primed immutable payloads. A miss remains missing, including on the first signal; no owning read or encoding is performed.</summary>
 public static EsDailySnapshotAuxiliaryPublication? ReadRuntime(MarketConditionCalendarFactsCache cache,EsDailySnapshotCaptureTrigger trigger,string contract,DateOnly session,IEnumerable<EsDailySnapshotAuxiliaryPublication> supplied)
 {
  if((trigger.GeneratedNs??trigger.SignalCreatedNs) is not {} signal||trigger.KnowledgeCutNs is not {} cut||!RuntimeCaches.TryGetValue(cache,out var state))return null;
  var at=DateTime.UnixEpoch.AddTicks(signal/100);var knowledge=DateTime.UnixEpoch.AddTicks(cut/100);
  var source=supplied as IReadOnlyList<EsDailySnapshotAuxiliaryPublication>??supplied.ToArray();
  var preparedEntries=Volatile.Read(ref state.Entries);
  var targets=ImmutableDictionary.CreateBuilder<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget>();long available=0;
  foreach(var code in Enum.GetValues<EsDailyStrategyCode>())
  {
   EsDailyResolvedConfiguration? config=null;long latest=long.MinValue;
   foreach(var publication in source)
    if(publication.Namespace==trigger.Namespace&&publication.EvaluationScopeId==trigger.EvaluationScopeId&&publication.Contract==contract&&publication.SessionDate==session.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)&&publication.AvailableNs<=cut&&publication.EffectiveFromNs<=(trigger.EventNs??signal)&&publication.AvailableNs>=latest&&publication.Targets.TryGetValue(code,out var target)&&target.Configuration?.Value is {} current)
    {config=current;latest=publication.AvailableNs;}
   if(TryConfiguration(config) is not {} policy)continue;
   if(!cache.TryReadRuntime(policy,at,knowledge,out var currentFacts)||currentFacts is null)continue;
   var before=Math.Max(policy.HighImpactBeforeMinutes,policy.RateDecisionBeforeMinutes);var after=Math.Max(policy.HighImpactAfterMinutes,policy.RateDecisionAfterMinutes);
   var key=(DateOnly.FromDateTime(at.AddMinutes(-after)),DateOnly.FromDateTime(at.AddMinutes(before)),before,after);
   var prepared=preparedEntries.GetValueOrDefault(key,[]).LastOrDefault(v=>ReferenceEquals(v.Facts,currentFacts));
   if(prepared is null)continue;
   targets[code]=prepared.Target;available=Math.Max(available,Ns(prepared.Facts.AvailableAtUtc));
  }
  return targets.Count==0?null:new(trigger.Namespace,trigger.EvaluationScopeId,contract,session.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),"OwningCalendarFullRoster.v1",available,0,targets.ToImmutable());
 }
 public static EsDailySnapshotAuxiliaryPublication? Read(MarketConditionCalendarFactsCache cache,EsDailySnapshotCaptureTrigger trigger,string contract,DateOnly session,IEnumerable<EsDailySnapshotAuxiliaryPublication> supplied,EsDailyCanonicalLimits limits)
 {
  if(trigger.SignalCreatedNs is not {} signal||trigger.KnowledgeCutNs is not {} cut)return null;
  DateTime Utc(long ns)=>DateTime.UnixEpoch.AddTicks(ns/100);
  var targets=ImmutableDictionary.CreateBuilder<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget>();long available=0;
  foreach(var code in Enum.GetValues<EsDailyStrategyCode>()){
   var config=supplied.OrderBy(p=>p.AvailableNs).Where(p=>p.AvailableNs<=cut&&p.Targets.ContainsKey(code)).Select(p=>p.Targets[code].Configuration?.Value).LastOrDefault(c=>c is not null);
   if(TryConfiguration(config) is not {} configuration)continue;
   if(!cache.TryRead(configuration,Utc(signal),Utc(cut),out var facts)||facts is null)continue;
   var target=Create(facts,limits);targets[code]=target;available=Math.Max(available,Ns(facts.AvailableAtUtc));
  }
  return targets.Count==0?null:new(trigger.Namespace,trigger.EvaluationScopeId,contract,session.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),"OwningCalendarFullRoster.v1",available,0,targets.ToImmutable());
 }
 public static MarketConditionEventRiskConfiguration? TryConfiguration(EsDailyResolvedConfiguration? config)
 {
  if(config?.CoverageLimits.Value is not {} scalars)return null;
  int? Scalar(string name){var values=scalars.Items.Where(v=>v.Name==name).ToArray();return values.Length==1&&values[0].Value is{Status:EsDailyFieldStatus.Present,Value.NumericType:EsDailyNumericType.Int64} value&&int.TryParse(value.Value!.ExactText,NumberStyles.Integer,CultureInfo.InvariantCulture,out var number)?number:null;}
  var before=Scalar("HighImpactBeforeMinutes");var after=Scalar("HighImpactAfterMinutes");var rateBefore=Scalar("RateDecisionBeforeMinutes");var rateAfter=Scalar("RateDecisionAfterMinutes");
  return before is {} b&&after is {} a&&rateBefore is {} rb&&rateAfter is {} ra?new(){HighImpactBeforeMinutes=b,HighImpactAfterMinutes=a,RateDecisionBeforeMinutes=rb,RateDecisionAfterMinutes=ra}:null;
 }
 public static EsDailySnapshotAuxiliaryTarget Create(MarketConditionPreparedCalendarFacts facts,EsDailyCanonicalLimits limits)
 {
  var rows=MessagePackSerializer.Serialize(facts.Rows.ToArray());var coverage=MessagePackSerializer.Serialize(facts.Coverage);
  // MessagePack timestamp encoding alone does not retain DateTime.Kind. Preserve original ticks/kinds independently.
  var dates=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(facts.Rows.Select(r=>new{eventTicks=r.EventDate.Ticks,eventKind=r.EventDate.Kind.ToString(),createdTicks=r.CreatedOn.Ticks,createdKind=r.CreatedOn.Kind.ToString()}).ToArray());
  var hash=Convert.ToHexStringLower(SHA256.HashData(rows.Concat(coverage).Concat(dates).ToArray()));
  var receipt=new EsDailySourceReceipt{SourceId=T("MarketConditionEventRiskAdapter.FullCalendarRoster"),SourceVersion=T(facts.Coverage.PolicyVersion),SourceOrdinal=N(facts.Generation,"cacheGeneration"),ObservedNs=N(Ns(facts.ValidatedAtUtc)),AvailableNs=N(Ns(facts.AvailableAtUtc)),ClockDomain=T(facts.ClockDomain),PayloadSha256=T(hash)};
  var payload=new EsDailyCanonicalValue.Map(new Dictionary<string,EsDailyCanonicalValue>{{"version",new EsDailyCanonicalValue.String(PayloadKey)},{"rosterMessagePackBase64",new EsDailyCanonicalValue.String(Convert.ToBase64String(rows))},{"coverageMessagePackBase64",new EsDailyCanonicalValue.String(Convert.ToBase64String(coverage))},{"originalLoadedAtUtc",new EsDailyCanonicalValue.String(facts.OriginalLoadedAtUtc.ToString("O"))},{"validatedAtUtc",new EsDailyCanonicalValue.String(facts.ValidatedAtUtc.ToString("O"))},{"availableAtUtc",new EsDailyCanonicalValue.String(facts.AvailableAtUtc.ToString("O"))}}.ToImmutableArray());
  payload=payload with{Entries=payload.Entries.Add(KeyValuePair.Create<string,EsDailyCanonicalValue>("originalDateTicksAndKindsJsonBase64",new EsDailyCanonicalValue.String(Convert.ToBase64String(dates))))};
  try{_=EsDailyCanonical.Encode(payload,limits);}catch(InvalidDataException error){return new(){Market=EsDailyField<EsDailyMarketFacts>.Present(new(){EconomicEvents=new(){Status=EsDailyFieldStatus.SourceFault,Reason="Full original calendar payload exceeds the declared technical capture bounds.",RawDiagnostic=error.Message},EventCoverageReceipt=EsDailyField<EsDailySourceReceipt>.Present(receipt)})};}
  var roster=facts.Rows.Select(row=>new EsDailyEconomicEvent{EventId=T(row.CountryCode+"|"+row.EventDate.ToString("O")+"|"+row.EventName),StartNs=OriginalEventTime(row.EventDate),Kind=T(row.EventName),Severity=row.Impact is {} severity?T(severity):new(),Receipt=EsDailyField<EsDailySourceReceipt>.Present(receipt)}).ToImmutableArray();
  var queryStart=DateTime.SpecifyKind(facts.FromDate.ToDateTime(TimeOnly.MinValue),DateTimeKind.Utc);var queryEnd=DateTime.SpecifyKind(facts.ToDate.AddDays(1).ToDateTime(TimeOnly.MinValue),DateTimeKind.Utc);var validUntil=facts.Coverage.ValidUntilUtc;
  var end=validUntil is{Kind:DateTimeKind.Utc} v?N(Ns(v<queryEnd?v:queryEnd)):new EsDailyField<EsDailyNumber>();
  return new(){Market=EsDailyField<EsDailyMarketFacts>.Present(new(){EconomicEvents=EsDailyField<EsDailyEconomicEventRoster>.Present(new(){Items=roster},receipt),EventCoverageStartNs=N(Ns(queryStart)),EventCoverageEndNs=end,EventCoverageReceipt=EsDailyField<EsDailySourceReceipt>.Present(receipt)}),Extensions=ImmutableDictionary<string,EsDailyCanonicalValue>.Empty.Add(PayloadKey,payload)};
 }
 static EsDailyField<EsDailyNumber> OriginalEventTime(DateTime value){if(value.Kind!=DateTimeKind.Utc)return new(){Status=EsDailyFieldStatus.NotCaptured,Reason="Original event timezone is unavailable; no UTC timestamp is invented.",RawDiagnostic=value.ToString("O")+"/"+value.Kind};try{return N(Ns(value));}catch(OverflowException){return new(){Status=EsDailyFieldStatus.SourceFault,Reason="Original event timestamp is outside nanosecond range.",RawDiagnostic=value.ToString("O")+"/ticks="+value.Ticks};}}
 static long Ns(DateTime value)=>checked((value.Ticks-DateTime.UnixEpoch.Ticks)*100);
 static EsDailyField<string> T(string value)=>EsDailyField<string>.Present(value);
 static EsDailyField<EsDailyNumber> N(long value,string unit="nanoseconds")=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,unit,"OriginalCalendarSource.v1",ExactText:value.ToString(CultureInfo.InvariantCulture)));
}
