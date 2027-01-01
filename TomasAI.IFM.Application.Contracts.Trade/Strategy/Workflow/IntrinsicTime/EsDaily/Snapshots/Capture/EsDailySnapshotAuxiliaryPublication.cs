using System.Collections.Immutable;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;

/// <summary>Independent producer publication; it never claims that a native ordinal view exists.</summary>
public sealed record EsDailySnapshotAuxiliaryPublication(string Namespace, string EvaluationScopeId,
 string Contract, string SessionDate, string SourceId, long AvailableNs, long EffectiveFromNs,
 ImmutableDictionary<EsDailyStrategyCode, EsDailySnapshotAuxiliaryTarget> Targets);
public sealed record EsDailySnapshotAuxiliaryTarget
{
 public ImmutableDictionary<string,EsDailyCanonicalValue> Extensions { get; init; }=ImmutableDictionary<string,EsDailyCanonicalValue>.Empty;
 public EsDailyField<EsDailyInstrumentSession>? InstrumentSession { get; init; }
 public EsDailyField<EsDailyResolvedConfiguration>? Configuration { get; init; }
 public EsDailyField<EsDailyCatalogAssignment>? Catalog { get; init; }
 public EsDailyField<EsDailyPreparationManifest>? Preparation { get; init; }
 public EsDailyField<EsDailyGuardManifest>? MorningBullGuard { get; init; }
 public EsDailyField<EsDailyH2Manifest>? History { get; init; }
 public EsDailyField<EsDailyMarketFacts>? Market { get; init; }
}
public static class EsDailySnapshotAuxiliaryCapture
{
 public static EsDailyStrategySnapshot Apply(EsDailyStrategySnapshot snapshot, EsDailySnapshotCaptureTrigger trigger,
  IReadOnlyList<EsDailySnapshotAuxiliaryPublication>? publications)
 {
  if(publications is null||trigger.KnowledgeCutNs is not {} cut||trigger.EventNs is not {} eventNs)return snapshot;
  var contract=trigger.InstrumentFacts?.Value?.Contract.Value;
  var session=trigger.InstrumentFacts?.Value?.ValueDate.Value;
  foreach(var publication in publications.OrderBy(p=>p.AvailableNs))
  {
   if(publication.Namespace!=trigger.Namespace||publication.EvaluationScopeId!=trigger.EvaluationScopeId||
    publication.Contract!=contract||publication.SessionDate!=session||publication.AvailableNs>cut||
    publication.EffectiveFromNs>eventNs||!publication.Targets.TryGetValue(snapshot.Identity.StrategyCode,out var target))continue;
   snapshot=snapshot with { InstrumentSession=target.InstrumentSession??snapshot.InstrumentSession, Configuration=target.Configuration??snapshot.Configuration,
    Catalog=target.Catalog??snapshot.Catalog, Preparation=target.Preparation??snapshot.Preparation,Market=target.Market is null?snapshot.Market:EsDailySnapshotMarketFactsMerge.Apply(snapshot.Market,target.Market),Extensions=snapshot.Extensions.SetItems(target.Extensions) };
   if(snapshot.Identity.StrategyCode==EsDailyStrategyCode.MorningBull)
    snapshot=snapshot with{MorningBull=EsDailyField<EsDailyMorningBullPayload>.Present((snapshot.MorningBull.Value??new()) with{
     Guard=target.MorningBullGuard??snapshot.MorningBull.Value?.Guard??new(),History=target.History??snapshot.MorningBull.Value?.History??new()})};
   else if(snapshot.Identity.StrategyCode==EsDailyStrategyCode.AfternoonBullFade&&target.History is not null)
    snapshot=snapshot with{AfternoonBullFade=EsDailyField<EsDailyAfternoonBullFadePayload>.Present((snapshot.AfternoonBullFade.Value??new()) with{History=target.History})};
   else if(snapshot.Identity.StrategyCode==EsDailyStrategyCode.AfternoonBearExtension&&target.History is not null)
    snapshot=snapshot with{AfternoonBearExtension=EsDailyField<EsDailyAfternoonBearExtensionPayload>.Present((snapshot.AfternoonBearExtension.Value??new()) with{History=target.History})};
  }
  return snapshot with{SnapshotHash=null};
 }
}
