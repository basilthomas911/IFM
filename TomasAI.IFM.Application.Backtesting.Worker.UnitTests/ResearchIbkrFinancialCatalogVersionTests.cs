using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;
public sealed class ResearchIbkrFinancialCatalogVersionTests
{
 static readonly DateTime At=new(2026,11,9,14,30,0,DateTimeKind.Utc);
 static StoredStrategyCatalogDefinition[] Published(int version,DateOnly date)=>Enum.GetValues<EsDailyStrategyKind>()
  .Select(kind=>EsDailyExecutionCatalog.Create(kind,42,stopRiskPolicy:version==1?null:new EsDailyStopRiskPolicy(1,.05m,2*ResearchIbkrCostProfile.FeePerSide(date),2),catalogVersion:version).Definitions.Single(x=>x.Key.Kind==StrategyCatalogKind.Deployment))
  .Select(x=>new StoredStrategyCatalogDefinition(x,new('b',64),CatalogLifecycleStatus.Published,At,"test",At,"test",null,null)).ToArray();
 static ReplayPortfolioFinancialBaseline Author(StoredStrategyCatalogDefinition[] catalogs)=>new ReplayPortfolioFinancialBaselineRecipe(1,Guid.NewGuid(),101,701,102,201,"research-test",new(0,5000,5000,50000,500000,10000,1,1),new(301,302,303,304,305,306),new(2026,11,9),new(2026,11,9),At,At.AddDays(1),FuturesCashAccountingPolicy.IntradayEsVariationMargin).Author(100000,catalogs,includeMorningBear:true);
 static ReplayPortfolioFinancialInput Input(ReplayPortfolioFinancialBaseline b)=>new(1,new('a',64),FinancialCanonicalHash.Compute(b),b,new(2026,11,9),100000,Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid());
 [Theory][InlineData(1)][InlineData(2)]
 public void Exact_normal_version_is_preserved_in_all_four_financial_bindings(int version)
 {
  var catalogs=Published(version,new(2026,11,9));var b=Author(catalogs);ReplayPortfolioFinancialPreparation.Validate(Input(b));
  var expected=catalogs.Select(x=>x.Definition.Key).ToHashSet();
  Assert.True(expected.SetEquals(b.Assignments.Select(x=>x.TradeStrategyFamily!.CatalogDeployment!)));
  Assert.All(b.Assignments,x=>Assert.Equal(version,x.TradeTemplateVersion));
  Assert.True(expected.SetEquals(b.Policy.TradeFamilyLimits.Select(x=>x.CatalogDeployment!)));
  Assert.True(expected.SetEquals(b.Fund.PermittedTradeStrategyFamilies.Select(x=>x.CatalogDeployment!)));
  Assert.Equal(100000,b.Policy.CapitalBase);Assert.Equal(1,b.Envelope.MaximumContracts);
 }
 [Theory][InlineData("2026-06-30","4.50")][InlineData("2026-07-01","4.48")]
 public void Research_date_fee_graph_accepts_version_two_without_changing_caps(string date,string fee)
 {
  var day=DateOnly.Parse(date);Assert.Equal(decimal.Parse(fee),2*ResearchIbkrCostProfile.FeePerSide(day));
  var b=Author(Published(2,day));ReplayPortfolioFinancialPreparation.Validate(Input(b));Assert.Equal(50000,b.Policy.MaximumMargin);Assert.Equal(1,b.Envelope.MaximumContracts);
 }
 [Fact]
 public void Duplicate_unknown_mixed_future_and_unpublished_catalogs_are_rejected()
 {
  var v2=Published(2,new(2026,11,9));var v1=Published(1,new(2026,11,9));
  var duplicate=v2.ToArray();duplicate[3]=duplicate[0];Assert.Throws<InvalidDataException>(()=>Author(duplicate));
  var mixed=v2.ToArray();mixed[0]=v1[0];Assert.Throws<InvalidDataException>(()=>Author(mixed));
  var unknown=v2.ToArray();unknown[0]=unknown[0] with {Definition=unknown[0].Definition with {Key=unknown[0].Definition.Key with {Id=Guid.NewGuid()}}};Assert.Throws<InvalidDataException>(()=>Author(unknown));
  var future=v2.Select(x=>x with {Definition=x.Definition with {Key=x.Definition.Key with {Version=3}}}).ToArray();Assert.Throws<InvalidDataException>(()=>Author(future));
  var unpublished=v2.ToArray();unpublished[0]=unpublished[0] with {Status=CatalogLifecycleStatus.Draft};Assert.Throws<InvalidDataException>(()=>Author(unpublished));
  var b=Author(v2);var assignments=b.Assignments.ToArray();assignments[0]=assignments[0] with {TradeStrategyFamily=assignments[0].TradeStrategyFamily! with {CatalogDeployment=v1[0].Definition.Key}};
  Assert.Throws<InvalidDataException>(()=>ReplayPortfolioFinancialPreparation.Validate(Input(b with {Assignments=assignments})));
  var policy=b.Policy with {TradeFamilyLimits=b.Policy.TradeFamilyLimits.Select((x,i)=>i==0?x with {CatalogDeployment=v1[0].Definition.Key}:x).ToArray()};
  Assert.Throws<InvalidDataException>(()=>ReplayPortfolioFinancialPreparation.Validate(Input(b with {Policy=policy})));
 }
}
