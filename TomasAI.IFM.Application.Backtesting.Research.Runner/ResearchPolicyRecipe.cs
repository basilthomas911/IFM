using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Canonical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.TradeSelection;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner;

/// <summary>Explicit current candidate policy model, independent of legacy outcome/cost inputs. Data only; no spending authority.</summary>
public sealed record ResearchPolicyRecipe(string RecipeId,string SpecificationSha256,int ProductId,int CatalogVersion,
 decimal PerTradeRiskFraction,decimal FuturesRoundTripCommissionUsd,int FuturesExecutionAllowanceTicks,decimal InitialCapitalUsd,
 EsDailyPortfolioParameterSet Portfolio,long MaximumSourceClockLeadMilliseconds=0)
{
 public const string Model="ResearchSimulation.CurrentCandidatePolicy.v1";
 public const string ResearchIbkrModel="ResearchSimulation.ResearchIbkrPolicy.v1";
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public string? ResearchCostProfileVersion {get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public DateOnly? ResearchSessionDate {get;init;}
 public void Validate(DateOnly? selectedSessionDate=null)
 {
  var supportedCost=RecipeId==Model
   ? FuturesRoundTripCommissionUsd==2m&&ResearchCostProfileVersion is null&&ResearchSessionDate is null
   : RecipeId==ResearchIbkrModel&&ResearchCostProfileVersion==TomasAI.IFM.Framework.TradeBroker.Contracts.ResearchIbkrCostProfile.Version&&
     ResearchSessionDate is{} date&&(!selectedSessionDate.HasValue||selectedSessionDate.Value==date)&&
     FuturesRoundTripCommissionUsd==2m*TomasAI.IFM.Framework.TradeBroker.Contracts.ResearchIbkrCostProfile.FeePerSide(date);
  if(!supportedCost||SpecificationSha256.Length!=64||ProductId<=0||CatalogVersion!=2||PerTradeRiskFraction!=.05m||FuturesExecutionAllowanceTicks!=2||InitialCapitalUsd!=100000m||Portfolio.MaximumContracts!=1||Portfolio.AccountAlias.Length==0||MaximumSourceClockLeadMilliseconds<0)
   throw new InvalidDataException("Explicit pinned current-candidate research recipe is unsupported; never fit policy to expected trades.");
 }
}
public sealed record ResearchPolicyProjection(EsDailySnapshotAuxiliaryPublication Publication,string RecipeSha256,
 ImmutableDictionary<EsDailyStrategyCode,TradeSelectionBinding> DraftBindings,bool SuppliesTradingAuthority=false);
public static class ResearchPolicyRecipeProjection
{
 public static ResearchPolicyProjection Create(ResearchPolicyRecipe recipe,EsDailyResolvedConfiguration basis,string snapshotNamespace,
 string evaluationScope,string contract,DateOnly date,long fromNs,long untilNs,EsDailyCanonicalLimits limits)
 {
  recipe.Validate(date);if(untilNs<=fromNs)throw new InvalidDataException("Explicit research policy interval is invalid.");
  var hash=Sha(JsonSerializer.Serialize(recipe,EsDailySnapshotJson.CreateOptions()));
  var portfolioHash=Sha(JsonSerializer.Serialize(recipe.Portfolio,EsDailySnapshotJson.CreateOptions()));
  var portfolioRef=new EsDailyParameterReference(recipe.Portfolio.ParameterSetId,recipe.Portfolio.Version,"strategy-workflow.es-daily-portfolio",portfolioHash);
  var stop=new EsDailyStopRiskPolicy(1,recipe.PerTradeRiskFraction,recipe.FuturesRoundTripCommissionUsd,recipe.FuturesExecutionAllowanceTicks);
  var fundingRecipe=new EsDailyCandidateFundingRecipe(new(EsDailyFundingRecipeContract.SchemaName),EsDailyFundingRecipeContract.PolicyId,1,
   "ResearchSimulation/Funding/"+hash,"Candidate","UTC",Number(fromNs),Number(untilNs),Money(25000),Money(50000),"USD","PerContract",recipe.RecipeId,recipe.SpecificationSha256,false);
  var fundingBytes=JsonSerializer.SerializeToUtf8Bytes(fundingRecipe,EsDailySnapshotJson.CreateOptions());
  var funding=EsDailyFundingRecipeContract.Bind(fundingBytes,Convert.ToHexStringLower(SHA256.HashData(fundingBytes)),fundingRecipe.PublicationReference,limits);
  var targets=ImmutableDictionary.CreateBuilder<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget>();
  var bindings=ImmutableDictionary.CreateBuilder<EsDailyStrategyCode,TradeSelectionBinding>();
  foreach(var target in Enum.GetValues<EsDailyStrategyCode>()){
   var kind=Enum.Parse<EsDailyStrategyKind>(target.ToString());
   var draft=EsDailyExecutionCatalog.Create(kind,recipe.ProductId,stopRiskPolicy:stop,catalogVersion:recipe.CatalogVersion);
   var parameter=EsDailyStrategyParameterSet.Create(kind) with{Workflow=draft.Reference};
   var binding=DraftBinding(draft,date,fromNs,untilNs);bindings[target]=binding;
   var p=EsDailyMarketPermission.Create(portfolioRef,EsDailyPolicyIds.For(kind));
   var market=new MarketConditionAssessmentBinding{ModeVersion=1,Parameters=p,PayloadSha256=MarketConditionAssessmentHash.Parameters(p)};
   var projected=EsDailySnapshotWorkflowConfiguration.ProjectResolved(basis,parameter,binding,market,recipe.Portfolio,portfolioHash,1,
    "ResearchSimulation/"+hash,date,recipe.MaximumSourceClockLeadMilliseconds,limits,funding);
   var metadata=projected.Extensions.SetItem("ES.Daily.CapturedWorkflowBindingValidity.v1",new EsDailyCanonicalValue.Map([
    KeyValuePair.Create<string,EsDailyCanonicalValue>("kind",new EsDailyCanonicalValue.String("BoundedResolvedWorkflowBinding")),
    KeyValuePair.Create<string,EsDailyCanonicalValue>("bindingSha256",new EsDailyCanonicalValue.String(binding.PayloadSha256)),
    KeyValuePair.Create<string,EsDailyCanonicalValue>("meaning",new EsDailyCanonicalValue.String("ResearchSimulation explicit immutable draft-policy interval; no publication/event-store/admission receipt."))]));
   metadata=metadata.Add("ResearchSimulation.CurrentCandidatePolicy.v1",new EsDailyCanonicalValue.Map([
    KeyValuePair.Create<string,EsDailyCanonicalValue>("recipeSha256",new EsDailyCanonicalValue.String(hash)),
    KeyValuePair.Create<string,EsDailyCanonicalValue>("specificationSha256",new EsDailyCanonicalValue.String(recipe.SpecificationSha256)),
    KeyValuePair.Create<string,EsDailyCanonicalValue>("suppliesTradingAuthority",new EsDailyCanonicalValue.Boolean(false))]));
   targets[target]=projected with{Extensions=metadata};
  }
  return new(new(snapshotNamespace,evaluationScope,contract,date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),recipe.RecipeId,fromNs,fromNs,targets.ToImmutable()),hash,bindings.ToImmutable());
 }
 static TradeSelectionBinding DraftBinding(EsDailyExecutionDraft draft,DateOnly date,long fromNs,long untilNs)
 {
  var from=DateTime.UnixEpoch.AddTicks(fromNs/100);var until=DateTime.UnixEpoch.AddTicks(untilNs/100);
  var nodes=draft.Definitions.Select(d=>SelectionCatalogTransport.From(new StoredStrategyCatalogDefinition(d,StrategyCatalogValidation.ContentHash(d),CatalogLifecycleStatus.Draft,from,"ResearchSimulation",null,null,null,null))).ToArray();
  var deployment=nodes.Single(n=>n.Key==draft.Reference.Deployment);var variant=nodes.Single(n=>n.Key==deployment.Variants.Single());
  var selection=new SelectionPipelinePolicySnapshot{Kind=CatalogPipelineParameterKind.TradeSelection,Id=draft.Selection.ParameterSetId,Version=draft.Selection.Version,SchemaVersion=draft.Selection.SchemaVersion,PayloadJson=TradeSelectionPolicy.Serialize(draft.Selection),PayloadSha256=TradeSelectionPolicy.Hash(draft.Selection),Status=CatalogLifecycleStatus.Draft};
  var composition=new SelectionPipelinePolicySnapshot{Kind=CatalogPipelineParameterKind.OrderComposition,Id=draft.Construction.ParameterSetId,Version=draft.Construction.Version,SchemaVersion=draft.Construction.SchemaVersion,PayloadJson=draft.Construction.Serialize(),PayloadSha256=draft.Construction.Hash(),Status=CatalogLifecycleStatus.Draft};
  var risk=new SelectionPipelinePolicySnapshot{Kind=CatalogPipelineParameterKind.RiskManagement,Id=draft.Risk.ParameterSetId,Version=draft.Risk.Version,SchemaVersion=draft.Risk.SchemaVersion,PayloadJson=draft.Risk.Serialize(),PayloadSha256=draft.Risk.Hash(),Status=CatalogLifecycleStatus.Draft};
  SelectionPipelinePolicyReference Ref(SelectionPipelinePolicySnapshot p)=>new(){Kind=p.Kind,Id=p.Id,Version=p.Version,PayloadSha256=p.PayloadSha256};
  var candidate=new SelectionCandidateBinding{SchemaVersion=1,AssignmentVersion=1,AssignmentPriority=0,DeploymentKey=deployment.Key,StrategyKey=deployment.Parent!,StructureKey=variant.Parent!,VariantKey=variant.Key,Product=deployment.Products.Single(),SelectionPolicyReference=Ref(selection),CompositionPolicyReference=Ref(composition),SpecializedParameterBindings=deployment.Parameters,FamilyKeys=nodes.Single(n=>n.Key==deployment.Parent).Families};
  return TradeSelectionContracts.Seal(new(){SchemaVersion=2,CatalogDefinitions=nodes,PipelinePolicies=[selection,composition,risk],Candidates=[candidate],CommonPolicy=Ref(selection),FrozenAtUtc=from,ValidUntilUtc=until,RequestedTradeDate=date,TradeDatePolicy="ResearchSimulation.ExplicitDate.v1"});
 }
 static string Sha(string value)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
 static EsDailyNumber Number(long value)=>new(EsDailyNumericType.Int64,"nanoseconds",ResearchPolicyRecipe.Model,ExactText:value.ToString(CultureInfo.InvariantCulture));
 static EsDailyNumber Money(decimal value)=>new(EsDailyNumericType.Decimal,"USD/contract",ResearchPolicyRecipe.Model,ExactText:value.ToString(CultureInfo.InvariantCulture));
}



