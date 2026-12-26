using System.Collections.Immutable;
using System.Security.Cryptography;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using static SnapshotAdapterFixture;
internal static class SnapshotRiskFixture
{
 static readonly CatalogKey Deployment=new(StrategyCatalogKind.Deployment,Guid.Parse("7566ab32-4a11-4130-a313-901fd27c9ae7"),1);
 static DateTime Time(long ns)=>DateTime.UnixEpoch.AddTicks(ns/100);
 internal static RiskParameterSet Policy()=>new(){SchemaVersion=2,ParameterSetId=Guid.Parse("965b6922-e762-4aa2-8881-790b3dad5910"),Version=2,TargetHorizon=TimeFrameType.Daily,Root="ES",Currency="USD",Environment="Emulator",MaximumUnits=1,PerTradeRiskFraction=.05m,RiskCapitalBasis="AvailableSettledCash",MarginMethodVersion=1,MarginPerGrossContract=25000m,FeePerGrossContract=1m,VariationReservePerGrossContract=1000m,IncrementalLossReserve=0,FuturesLossBasis=EsDailyStopRiskPolicy.Basis,FuturesRoundTripCommissionUsd=2m,FuturesExecutionAllowanceTicks=2};
 internal static EsDailyStrategySnapshot Ready(EsDailyStrategyCode code=EsDailyStrategyCode.MorningBull)
 {
  return ForSnapshot(Input(code));
 }
 internal static EsDailyStrategySnapshot ForSnapshot(EsDailyStrategySnapshot s)
 {
  var policy=Policy();var cfg=s.Configuration.Value!;
  cfg=cfg with{RiskPolicy=P(policy.Hash()),MinimumMarginPerContract=D(25000m,"USD"),RequiredCapitalPerContract=D(50000m,"USD"),FundingPolicy=P(EsDailyFundingRecipeContract.PolicyId)};
  var bytes=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Fixtures/minimum25000-required50000.candidate.json"));
  var recipe=EsDailyFundingRecipeContract.Bind(bytes,Convert.ToHexStringLower(SHA256.HashData(bytes)),"IsolatedCandidate/ES.Daily.Funding.Minimum25000.Capital50000/v1",Limits);
  var metadata=new EsDailyCanonicalValue.Map(new Dictionary<string,EsDailyCanonicalValue>{{"payloadJson",new EsDailyCanonicalValue.String(policy.Serialize())},{"payloadSha256",new EsDailyCanonicalValue.String(policy.Hash())},{"environment",new EsDailyCanonicalValue.String(policy.Environment)}}.ToImmutableArray());
  s=s with{Configuration=P(cfg),Catalog=P(s.Catalog.Value! with{DeploymentId=P(TradeSelectionContracts.KeyText(Deployment))}),Extensions=s.Extensions.SetItem("ES.Daily.ResolvedPortfolioParameters.v1",new EsDailyCanonicalValue.Map(new Dictionary<string,EsDailyCanonicalValue>{{"portfolioId",new EsDailyCanonicalValue.Integer("100")},{"fundId",new EsDailyCanonicalValue.Integer("200")},{"accountAlias",new EsDailyCanonicalValue.String("Paper.Synthetic")}}.ToImmutableArray())).SetItem("ES.Daily.ResolvedRiskPolicy.v1",metadata).SetItem(EsDailyFundingRecipeContract.ExtensionKey,EsDailyFundingRecipeContract.Metadata(recipe)).SetItem("ES.Daily.ResolvedProduct.v1",new EsDailyCanonicalValue.Map(new Dictionary<string,EsDailyCanonicalValue>{{"symbol",new EsDailyCanonicalValue.String("ES")},{"exchange",new EsDailyCanonicalValue.String("CME")},{"currency",new EsDailyCanonicalValue.String("USD")}}.ToImmutableArray())),SnapshotHash=null};
  return WithAuthority(s,Authority(s));
 }
 internal static EsDailyCapturedRiskAuthority Authority(EsDailyStrategySnapshot s)
 {
  var a=new RiskSizingAuthority(100,200,Deployment,FinancialScopeKeys.Underlying("ES","CME","USD"),1_000_000m,1_000_000m,50_000m,[],[],Time(At),Time(At+1_000_000_000),"Emulator");
  // Authored synthetic capacity observations, not the output of a risk/evaluation function.
  var limits=ImmutableArray.CreateBuilder<CapacityLimit>();
  foreach(var scope in new[]{(CapacityScopeKind.Portfolio,FinancialScopeKeys.Portfolio(100)),(CapacityScopeKind.Fund,FinancialScopeKeys.Fund(200)),(CapacityScopeKind.Deployment,FinancialScopeKeys.Deployment(Deployment))}){
   foreach(var measure in new[]{CapacityMeasure.SettlementCash,CapacityMeasure.LossCharge,CapacityMeasure.Margin,CapacityMeasure.GrossNotional})limits.Add(new(scope.Item1,scope.Item2,measure,CapacityUnit.Usd,10_000_000m,true));
   limits.Add(new(scope.Item1,scope.Item2,CapacityMeasure.PositionSlots,CapacityUnit.Positions,10_000_000m,true));
   if(scope.Item1!=CapacityScopeKind.Portfolio)limits.Add(new(scope.Item1,scope.Item2,CapacityMeasure.GrossContracts,CapacityUnit.Contracts,scope.Item1==CapacityScopeKind.Fund?1m:10_000_000m,true));
  }
  limits.Add(new(CapacityScopeKind.Underlying,a.UnderlyingId,CapacityMeasure.Delta,CapacityUnit.NormalizedDelta,10_000_000m,true));limits.Add(new(CapacityScopeKind.Underlying,a.UnderlyingId,CapacityMeasure.Gamma,CapacityUnit.NormalizedGamma,10_000_000m,true));limits.Add(new(CapacityScopeKind.Underlying,a.UnderlyingId,CapacityMeasure.Vega,CapacityUnit.NormalizedVega,10_000_000m,true));a=a with{Limits=limits.ToImmutable()};
  return new(s.Identity.Namespace,s.Identity.EvaluationScopeId,s.InstrumentSession.Value!.Contract.Value!,"Paper.Synthetic","ControlledAuthority.v1","SyntheticControlled",true,new(){SourceId=P("SyntheticControlled.FinancialInput"),SourceVersion=P("1"),AvailableNs=N(At)},a);
 }
 static EsDailyStrategySnapshot WithAuthority(EsDailyStrategySnapshot s,EsDailyCapturedRiskAuthority a){s=s with{Extensions=s.Extensions.SetItem(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,EsDailyCapturedRiskAuthorityCodec.Write(a)),SnapshotHash=null};return s with{SnapshotHash=EsDailySnapshotWire.Hash(s,Limits)};}
}
