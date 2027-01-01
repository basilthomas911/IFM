using System.Collections.Immutable;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.MarketCondition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Model;
using TomasAI.IFM.Framework.Caching;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;
/// <summary>Full source roster/download evidence, never a Clear/Blocked strategy decision.</summary>
public sealed record MarketConditionPreparedCalendarFacts(long Generation,DateOnly FromDate,DateOnly ToDate,
 int CollectionBeforeMinutes,int CollectionAfterMinutes,DateTime OriginalLoadedAtUtc,DateTime ValidatedAtUtc,
 DateTime AvailableAtUtc,string ClockDomain,MarketConditionCalendarDownloadEvidence Coverage,
 ImmutableArray<EconomicCalendarReadModel> Rows);
/// <summary>Pure bounded source cache. No I/O, waiting, repair or event-window eligibility decision.</summary>
public sealed class MarketConditionCalendarFactsCache(int capacity=4,int versionsPerKey=8)
{
 long publicationFaults;string? lastFault;
 public long PublicationFaults=>Interlocked.Read(ref publicationFaults);
 public string? LastPublicationFault{get{lock(gate)return lastFault;}}
 public void RecordPublicationFault(string category){Interlocked.Increment(ref publicationFaults);lock(gate)lastFault=category.Length>128?category[..128]:category;}
 readonly object gate=new();readonly Dictionary<(DateOnly,DateOnly,int,int),ImmutableArray<MarketConditionPreparedCalendarFacts>> entries=[];
 public void Publish(MarketConditionPreparedCalendarFacts facts)
 {
  if(capacity<1||versionsPerKey<1||facts.Rows.IsDefault||facts.Rows.Length>10000||facts.AvailableAtUtc.Kind!=DateTimeKind.Utc||facts.ValidatedAtUtc.Kind!=DateTimeKind.Utc||facts.OriginalLoadedAtUtc.Kind!=DateTimeKind.Utc||facts.AvailableAtUtc<facts.OriginalLoadedAtUtc||string.IsNullOrWhiteSpace(facts.ClockDomain))throw new InvalidDataException("CALENDAR.SOURCE_PUBLICATION_INVALID");
  var frozen=facts with{Rows=facts.Rows.Select(r=>r with{}).ToImmutableArray(),Coverage=facts.Coverage with{Attempts=facts.Coverage.Attempts}};
  var key=(facts.FromDate,facts.ToDate,facts.CollectionBeforeMinutes,facts.CollectionAfterMinutes);
  lock(gate){if(!entries.ContainsKey(key)&&entries.Count>=capacity)entries.Remove(entries.Keys.First());entries[key]=entries.GetValueOrDefault(key,[]).Append(frozen).TakeLast(versionsPerKey).ToImmutableArray();}
 }
 public bool TryRead(MarketConditionEventRiskConfiguration configuration,DateTime sourceAtUtc,DateTime knowledgeCutUtc,out MarketConditionPreparedCalendarFacts? facts)
 {
  if(!TryReadRuntime(configuration,sourceAtUtc,knowledgeCutUtc,out var frozen)){facts=null;return false;}
  facts=frozen! with{Rows=frozen!.Rows.Select(r=>r with{}).ToImmutableArray(),Coverage=frozen.Coverage with{Attempts=frozen.Coverage.Attempts}};return true;
 }
 /// <summary>Zero-copy view of the frozen owner publication, with the same latest-as-of and validity semantics as TryRead. No payload preparation or roster cloning.</summary>
 public bool TryReadRuntime(MarketConditionEventRiskConfiguration configuration,DateTime sourceAtUtc,DateTime knowledgeCutUtc,out MarketConditionPreparedCalendarFacts? facts)
 {
  facts=null;if(sourceAtUtc.Kind!=DateTimeKind.Utc||knowledgeCutUtc.Kind!=DateTimeKind.Utc)return false;
  var before=Math.Max(configuration.HighImpactBeforeMinutes,configuration.RateDecisionBeforeMinutes);var after=Math.Max(configuration.HighImpactAfterMinutes,configuration.RateDecisionAfterMinutes);
  var key=(DateOnly.FromDateTime(sourceAtUtc.AddMinutes(-after)),DateOnly.FromDateTime(sourceAtUtc.AddMinutes(before)),before,after);
  lock(gate){if(!entries.TryGetValue(key,out var versions))return false;var found=versions.LastOrDefault(v=>v.AvailableAtUtc<=knowledgeCutUtc&&v.ValidatedAtUtc<=knowledgeCutUtc&&v.Generation==ReadCacheInvalidation.Calendar);
   if(found is null||!found.Coverage.CoverageConfirmed||found.Coverage.ValidUntilUtc is not {} validUntil||validUntil<=sourceAtUtc)return false;facts=found;return true;}
 }
}
