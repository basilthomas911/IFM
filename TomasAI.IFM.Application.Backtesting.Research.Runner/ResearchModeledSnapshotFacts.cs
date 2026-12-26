using System.Collections.Immutable;
using System.Globalization;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner;

/// <summary>Modeled missing historical inputs, explicitly separate from preserved raw price/volume/indicators. No live financial capabilities.</summary>
public sealed record ResearchMissingMarketModel(string ModelId,string ManifestSha256,decimal SpreadTicks,decimal DisplayedSize,
 bool Healthy,bool Continuous,bool EmptyEconomicCalendar)
{
 public const string Version="ResearchSimulation.MissingMarketInputs.v1";
 public void Validate(){if(ModelId!=Version||ManifestSha256.Length!=64||SpreadTicks!=1||DisplayedSize!=10||!Healthy||!Continuous||!EmptyEconomicCalendar)throw new InvalidDataException("Explicit research market model is unsupported.");}
}
public static class ResearchModeledSnapshotFacts
{
 public static EsDailySnapshotAuxiliaryPublication Market(ResearchMissingMarketModel model,ResearchPolicyProjection policy,
  long eventNs,long sourceOrdinal,decimal lastPrice,EsDailyIndicatorFacts actualCausalIndicators,
  EsDailyInstrumentSession actualSession)
 {
  model.Validate();if(lastPrice<=0||lastPrice%.25m!=0||sourceOrdinal<=0)throw new InvalidDataException("Original raw ES row must be positive/on tick and one-based.");
  var receipt=Receipt(model.ModelId,model.ManifestSha256,eventNs,sourceOrdinal);
  var market=new EsDailyMarketFacts{Bid=D(lastPrice,"points"),Ask=D(lastPrice+.25m*model.SpreadTicks,"points"),BidSize=D(model.DisplayedSize,"contracts"),AskSize=D(model.DisplayedSize,"contracts"),Spread=D(.25m*model.SpreadTicks,"points"),
   QuoteReceipt=F(receipt with{SourceEpoch=T(model.ModelId)}),
   FeedGeneration=T(model.ModelId),FeedContinuous=F(new EsDailyFlag(model.Continuous)),FeedHealthy=F(new EsDailyFlag(model.Healthy)),FeedReceipt=F(receipt),
   CurrentIndicators=F(actualCausalIndicators),EconomicEvents=F(new EsDailyEconomicEventRoster()),EventCoverageStartNs=N(eventNs,"nanoseconds"),EventCoverageEndNs=N(checked(eventNs+900_000_000_000),"nanoseconds")};
  var targets=policy.Publication.Targets.ToImmutableDictionary(k=>k.Key,k=>{
   var p=k.Value;var calendar=receipt with{SourceVersion=p.Configuration!.Value!.CalendarCoveragePolicy};
   return p with{Market=F(market with{EventCoverageReceipt=F(calendar)}),InstrumentSession=F(actualSession with{Windows=p.InstrumentSession!.Value!.Windows},receipt),Extensions=p.Extensions.Add(model.ModelId,new EsDailyCanonicalValue.String(model.ManifestSha256))};});
  return policy.Publication with{AvailableNs=eventNs,EffectiveFromNs=eventNs,Targets=targets};
 }
 /// <summary>Caller provides pinned scope limits and actual post-monitor simulator usage. This DTO cannot reserve/spend money.</summary>
 public static EsDailySnapshotAuxiliaryPublication Portfolio(EsDailySnapshotAuxiliaryPublication publication,ResearchPolicyRecipe recipe,
  long atNs,decimal availableCash,decimal riskCapital,ImmutableDictionary<EsDailyStrategyCode,ImmutableArray<CapacityLimit>> declaredLimits,
  ImmutableDictionary<EsDailyStrategyCode,ImmutableArray<CapacityUsed>> actualModeledUsage)
 {
  recipe.Validate();var when=DateTime.UnixEpoch.AddTicks(atNs/100);var until=when.AddSeconds(30);
  var targets=publication.Targets.ToImmutableDictionary(k=>k.Key,k=>{
   var deployment=EsDailyPolicyIds.ExecutionDeployment(Enum.Parse<TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyStrategyKind>(k.Key.ToString())) with{Version=recipe.CatalogVersion};
   var authority=new RiskSizingAuthority(recipe.Portfolio.PortfolioId,recipe.Portfolio.FundId,deployment,FinancialScopeKeys.Underlying("ES","CME","USD"),availableCash,riskCapital,riskCapital*recipe.PerTradeRiskFraction,
    declaredLimits[k.Key],actualModeledUsage[k.Key],when,until,"Emulator");
   if(!EsDailyCapturedRiskAuthorityCodec.HasAllRequiredScopes(authority))throw new InvalidDataException("Pinned research scope-limit roster is incomplete.");
   var limitKeys=authority.Limits.Select(l=>(l.ScopeKind,l.ScopeKey,l.Measure,l.Unit)).ToArray();
   var usageKeys=authority.Usage.Select(l=>(l.ScopeKind,l.ScopeKey,l.Measure,l.Unit)).ToArray();
   if(limitKeys.Distinct().Count()!=limitKeys.Length||usageKeys.Distinct().Count()!=usageKeys.Length||!limitKeys.ToHashSet().SetEquals(usageKeys))throw new InvalidDataException("Research usage must explicitly cover each exact limit; missing usage cannot mean flat.");
   var captured=new EsDailyCapturedRiskAuthority(publication.Namespace,publication.EvaluationScopeId,publication.Contract,recipe.Portfolio.AccountAlias,
    "ResearchSimulation.PortfolioState.v1","SyntheticControlled",true,Receipt("ResearchSimulation.PortfolioState.v1",recipe.SpecificationSha256,atNs,1),authority);
   return k.Value with{Extensions=k.Value.Extensions.SetItem(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,EsDailyCapturedRiskAuthorityCodec.Write(captured))};});
  return publication with{AvailableNs=atNs,EffectiveFromNs=atNs,Targets=targets};
 }
 static EsDailySourceReceipt Receipt(string model,string hash,long ns,long ordinal)=>new(){SourceId=T(model),SourceVersion=T(model),ManifestId=T(hash),PayloadSha256=T(hash),EventNs=N(ns,"nanoseconds"),ObservedNs=N(ns,"nanoseconds"),AvailableNs=N(ns,"nanoseconds"),SourceOrdinal=N(ordinal,"recordOrdinal"),ClockDomain=T("ResearchSimulation.SourceEventTime.v1")};
 static EsDailyField<T> F<T>(T v,EsDailySourceReceipt? r=null)where T:class=>EsDailyField<T>.Present(v,r);
 static EsDailyField<string> T(string v)=>F(v);
 static EsDailyField<EsDailyNumber> N(long v,string unit)=>F(new EsDailyNumber(EsDailyNumericType.Int64,unit,ResearchMissingMarketModel.Version,ExactText:v.ToString(CultureInfo.InvariantCulture)));
 static EsDailyField<EsDailyNumber> D(decimal v,string unit)=>F(new EsDailyNumber(EsDailyNumericType.Decimal,unit,ResearchMissingMarketModel.Version,ExactText:v.ToString(CultureInfo.InvariantCulture)));
}




