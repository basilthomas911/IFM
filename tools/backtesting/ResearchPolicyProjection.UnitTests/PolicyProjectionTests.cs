using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;
public partial class PolicyProjectionTests
{
 const long Start=1793664000000000000;
 static ResearchPolicyRecipe Recipe()=>new(ResearchPolicyRecipe.Model,new string('a',64),1,2,.05m,2,2,100000,new(){ParameterSetId=Guid.Parse("dca81756-7fbd-46a5-b0e5-63ddfb310764"),Version=1,AccountAlias="ResearchSimulation",FundId=1,PortfolioId=1,MaximumContracts=1});
 static ResearchPolicyProjection Run(ResearchPolicyRecipe? r=null)=>ResearchPolicyRecipeProjection.Create(r??Recipe(),new(){BundleId=EsDailyField<string>.Present("ResearchSimulation"),ContentSha256=EsDailyField<string>.Present(new string('b',64)),PolicyVersion=EsDailyField<string>.Present("1"),Enabled=EsDailyField<EsDailyFlag>.Present(new(true))},"ResearchSimulation","ResearchSimulation","ES20261218",new(2026,11,3),Start,Start+86400000000000,new(64,100000,16777216));
 [Fact] public void AllFourUseActualPolicyProjectionAndCurrentModule(){var p=Run();Assert.Equal(4,p.Publication.Targets.Count);Assert.False(p.SuppliesTradingAuthority);foreach(var t in p.Publication.Targets.Values){Assert.NotNull(t.Configuration!.Value);Assert.Equal("0.05",t.Configuration.Value!.RiskLimit.Value!.ExactText);Assert.Equal("25000",t.Configuration.Value.MinimumMarginPerContract.Value!.ExactText);Assert.Equal("50000",t.Configuration.Value.RequiredCapitalPerContract.Value!.ExactText);var json=JsonSerializer.Serialize(t.Extensions["ES.Daily.ResolvedMarketCalculationPolicy.v1"],EsDailySnapshotJson.CreateOptions());Assert.Contains(typeof(DailyFuturesGateCalculator).Assembly.ManifestModule.ModuleVersionId.ToString("D"),json);}}
 [Fact] public void DraftsNeverClaimPublishedOrRecordedAuthority(){var p=Run();foreach(var b in p.DraftBindings.Values){Assert.All(b.CatalogDefinitions,n=>Assert.Equal(CatalogLifecycleStatus.Draft,n.Status));Assert.All(b.PipelinePolicies,n=>Assert.Equal(CatalogLifecycleStatus.Draft,n.Status));}Assert.False(p.SuppliesTradingAuthority);}
 [Fact] public void SameInputsHaveDeterministicHashes(){var a=Run();var b=Run();Assert.Equal(a.RecipeSha256,b.RecipeSha256);foreach(var key in a.Publication.Targets.Keys){Assert.Equal(a.Publication.Targets[key].Configuration!.Value!.ContentSha256.Value,b.Publication.Targets[key].Configuration!.Value!.ContentSha256.Value);Assert.Equal(a.DraftBindings[key].PayloadSha256,b.DraftBindings[key].PayloadSha256);}}
 [Theory][InlineData(.02,2,2,100000)][InlineData(.05,29.5,2,100000)][InlineData(.05,2,2,1000000)] public void CannotSilentlyFitPolicyOrCapital(double risk,double commission,int allowance,int capital)=>Assert.Throws<InvalidDataException>(()=>Run(Recipe() with{PerTradeRiskFraction=(decimal)risk,FuturesRoundTripCommissionUsd=(decimal)commission,FuturesExecutionAllowanceTicks=allowance,InitialCapitalUsd=capital}));
 [Fact] public void WindowsComeFromNormalStrategyAuthoring(){var p=Run();Assert.Single(p.Publication.Targets[EsDailyStrategyCode.MorningBull].InstrumentSession!.Value!.Windows.Value!.Items);Assert.Equal(2,p.Publication.Targets[EsDailyStrategyCode.AfternoonBearExtension].InstrumentSession!.Value!.Windows.Value!.Items.Length);}
}

