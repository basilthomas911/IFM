using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner;
public sealed record ResearchPortfolioExposure(string CandidateId,EsDailyStrategyCode Owner,int Direction,decimal SettlementCash,decimal LossCharge,decimal Margin,decimal GrossNotional,bool Pending);
public sealed record ResearchPortfolioScopeModel(decimal SettlementCashMaximum=100000,decimal LossChargeMaximum=5000,decimal MarginMaximum=50000,decimal GrossNotionalMaximum=500000,int PositionSlots=1,int GrossContracts=1,decimal DeltaMaximum=50,decimal GammaMaximum=0,decimal VegaMaximum=0)
{
 public const string Version="ResearchSimulation.FixedInitial100000.OneES.Capacity.v1";
 [System.Text.Json.Serialization.JsonIgnore] public string Hash=>Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this,EsDailySnapshotJson.CreateOptions())));
 public void Validate(){if(this!=new ResearchPortfolioScopeModel())throw new InvalidDataException("The predeclared research capacity roster cannot be fitted to outcomes.");}
}
public sealed record ResearchPortfolioProjection(decimal AvailableCash,decimal RiskCapital,ImmutableDictionary<EsDailyStrategyCode,ImmutableArray<CapacityLimit>> Limits,ImmutableDictionary<EsDailyStrategyCode,ImmutableArray<CapacityUsed>> Usage,string Model,string ModelSha256);
public static class ResearchPortfolioScopeProjection
{
 public static ResearchPortfolioProjection Create(ResearchPortfolioScopeModel model,ResearchPolicyRecipe recipe,decimal actualRealizedPnl,decimal actualMarkedPnl,bool positionOpen,bool entryPending,ResearchPortfolioExposure? actualExposure)
 {
  model.Validate();recipe.Validate();if(positionOpen&&entryPending||((positionOpen||entryPending)!=(actualExposure is not null)))throw new InvalidDataException("Actual simulator capacity state/exposure disagree; missing is not flat.");
  if(actualExposure is{} e&&(string.IsNullOrEmpty(e.CandidateId)||e.Direction is not(1 or -1)||e.Pending!=entryPending||e.SettlementCash<0||e.LossCharge<0||e.Margin<0||e.GrossNotional<=0))throw new InvalidDataException("Actual retained instruction exposure is required.");
  var limits=ImmutableDictionary.CreateBuilder<EsDailyStrategyCode,ImmutableArray<CapacityLimit>>();var usages=ImmutableDictionary.CreateBuilder<EsDailyStrategyCode,ImmutableArray<CapacityUsed>>();
  var underlying=FinancialScopeKeys.Underlying("ES","CME","USD");
  foreach(var target in Enum.GetValues<EsDailyStrategyCode>()){
   var deployment=EsDailyPolicyIds.ExecutionDeployment(Enum.Parse<EsDailyStrategyKind>(target.ToString())) with{Version=recipe.CatalogVersion};
   var rows=ImmutableArray.CreateBuilder<CapacityLimit>();
   foreach(var scope in new[]{(CapacityScopeKind.Portfolio,FinancialScopeKeys.Portfolio(recipe.Portfolio.PortfolioId)),(CapacityScopeKind.Fund,FinancialScopeKeys.Fund(recipe.Portfolio.FundId)),(CapacityScopeKind.Deployment,FinancialScopeKeys.Deployment(deployment))}){
    void Add(CapacityMeasure measure,CapacityUnit unit,decimal maximum)=>rows.Add(new(scope.Item1,scope.Item2,measure,unit,maximum,true));
    Add(CapacityMeasure.SettlementCash,CapacityUnit.Usd,model.SettlementCashMaximum);Add(CapacityMeasure.LossCharge,CapacityUnit.Usd,model.LossChargeMaximum);Add(CapacityMeasure.Margin,CapacityUnit.Usd,model.MarginMaximum);Add(CapacityMeasure.GrossNotional,CapacityUnit.Usd,model.GrossNotionalMaximum);Add(CapacityMeasure.PositionSlots,CapacityUnit.Positions,model.PositionSlots);
    if(scope.Item1!=CapacityScopeKind.Portfolio)Add(CapacityMeasure.GrossContracts,CapacityUnit.Contracts,model.GrossContracts);
   }
   rows.Add(new(CapacityScopeKind.Underlying,underlying,CapacityMeasure.Delta,CapacityUnit.NormalizedDelta,model.DeltaMaximum,true));rows.Add(new(CapacityScopeKind.Underlying,underlying,CapacityMeasure.Gamma,CapacityUnit.NormalizedGamma,model.GammaMaximum,true));rows.Add(new(CapacityScopeKind.Underlying,underlying,CapacityMeasure.Vega,CapacityUnit.NormalizedVega,model.VegaMaximum,true));
   limits[target]=rows.ToImmutable();
   usages[target]=rows.Select(l=>{var owns=actualExposure is{} x&&(l.ScopeKind!=CapacityScopeKind.Deployment||x.Owner==target);var amount=!owns?0:l.Measure switch{CapacityMeasure.SettlementCash=>actualExposure!.SettlementCash,CapacityMeasure.LossCharge=>actualExposure!.LossCharge,CapacityMeasure.Margin=>actualExposure!.Margin,CapacityMeasure.GrossNotional=>actualExposure!.GrossNotional,CapacityMeasure.PositionSlots or CapacityMeasure.GrossContracts=>1,CapacityMeasure.Delta=>50,CapacityMeasure.Gamma or CapacityMeasure.Vega=>0,_=>throw new InvalidDataException("Unknown modeled exposure measure.")};return new CapacityUsed(l.ScopeKind,l.ScopeKey,l.Measure,l.Unit,0,entryPending?amount:0,positionOpen?amount:0);}).ToImmutableArray();
  }
  return new(recipe.InitialCapitalUsd+actualRealizedPnl-(actualExposure?.SettlementCash??0),recipe.InitialCapitalUsd+actualMarkedPnl,limits.ToImmutable(),usages.ToImmutable(),ResearchPortfolioScopeModel.Version,model.Hash);
 }
}

