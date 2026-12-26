using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Ifm.ResearchNormalPreparation;
using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Strategy.StrategyCatalog;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Canonical;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Configuration;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.TradeSelection;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection;

namespace Ifm.InMemoryCSharp;

public sealed record PreparedPolicyResult(string Classification,string Producer,bool SuppliesFinancialAuthority,
    ImmutableDictionary<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget> Targets,
    ImmutableDictionary<EsDailyStrategyCode,EsDailyStrategySnapshot> Bindings);

/// <summary>Prepare synthetic declared policy inputs once through normal authoring/resolver/projection code.
/// This does not claim an actual publication or a financial admission.</summary>
public static class PreparedPolicyProjection
{
    public static async Task<PreparedPolicyResult> CreateFromRecipeAsync(ImmutableArray<EsDailyStrategySnapshot> supplied,
        ResearchPreparationRecipe recipe,EsDailyBoundFundingRecipe funding,DateTime frozenAtUtc,DateTime validUntilUtc,
        Guid runId,EsDailyCanonicalLimits limits,CancellationToken token=default)
    {
        if(supplied.Length!=4||supplied.Select(s=>s.Identity.StrategyCode).Distinct().Count()!=4||runId==Guid.Empty||
            frozenAtUtc.Kind!=DateTimeKind.Utc||validUntilUtc.Kind!=DateTimeKind.Utc||validUntilUtc<=frozenAtUtc||validUntilUtc-frozenAtUtc>TimeSpan.FromDays(1))
            throw new InvalidDataException("IM.POLICY.EXPLICIT_FOUR_TARGETS_AND_BOUNDED_CLOCK_REQUIRED");
        ResearchPreparationInputs.Validate(recipe);
        if(supplied.Any(s=>s.InstrumentSession.Value?.Contract.Value!=recipe.Contract||s.InstrumentSession.Value?.ValueDate.Value!=recipe.ValueDate.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)))
            throw new InvalidDataException("IM.POLICY.RECIPE_SESSION_MISMATCH");
        // Pure existing authoring creates typed parameter requests; no history is loaded or recalculated here.
        var declared=ResearchPreparationInputs.Author(recipe,new(runId,1,runId,runId),new CmeFuturesMarketSessionCalendar()).DeploymentTemplate.Request;
        var rootReference=new EsDailyParameterReference(declared.Portfolio.ParameterSetId,declared.Portfolio.Version,"strategy-workflow.es-daily-portfolio",
            TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily.EsDailyDeploymentCommands.Hash(declared.Portfolio));
        var targets=ImmutableDictionary.CreateBuilder<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget>();
        var bindings=ImmutableDictionary.CreateBuilder<EsDailyStrategyCode,EsDailyStrategySnapshot>();
        foreach(var snapshot in supplied)
        {
            token.ThrowIfCancellationRequested();var target=snapshot.Identity.StrategyCode;
            var basis=snapshot.Configuration.Value??throw new InvalidDataException("IM.POLICY.CONFIGURATION_BASIS_REQUIRED");
            var capturedCatalog=snapshot.Catalog.Value??throw new InvalidDataException("IM.POLICY.CAPTURED_CATALOG_REQUIRED");
            if(!int.TryParse(capturedCatalog.DeploymentId.Value?.Split('.').Last(),NumberStyles.None,CultureInfo.InvariantCulture,out var catalogVersion)||catalogVersion<1||
                !int.TryParse(capturedCatalog.ProductId.Value,NumberStyles.None,CultureInfo.InvariantCulture,out var product)||product<1)
                throw new InvalidDataException("IM.POLICY.CATALOG_VERSION_AND_PRODUCT_REQUIRED");
            var productMap=(EsDailyCanonicalValue.Map)snapshot.Extensions["ES.Daily.ResolvedProduct.v1"];
            var exchange=Text(productMap,"exchange");
            var originalParameter=declared.Strategies.Single(p=>p.Kind.ToString()==target.ToString());
            var draft=EsDailyExecutionCatalog.Create(originalParameter.Kind,product,exchange,recipe.StopRiskPolicy,catalogVersion);
            var parameter=originalParameter with{Workflow=draft.Reference};
            // Do not accept a changed normal default graph/risk policy by silently stamping new implementation identities.
            var capturedRisk=(EsDailyCanonicalValue.Map)snapshot.Extensions["ES.Daily.ResolvedRiskPolicy.v1"];
            if(Text(capturedRisk,"payloadSha256")!=draft.Risk.Hash())throw new InvalidDataException("IM.POLICY.DECLARED_RISK_DIFFERS_FROM_CAPTURE");
            var policies=new Dictionary<Guid,SelectionPipelinePolicySnapshot>();
            void Add(CatalogPipelineParameterKind kind,Guid id,int version,int schema,string payload,string hash)=>policies.Add(id,new(){Kind=kind,Id=id,Version=version,SchemaVersion=(short)schema,PayloadJson=payload,PayloadSha256=hash,Status=CatalogLifecycleStatus.Published,EffectiveFromUtc=frozenAtUtc.AddDays(-2)});
            Add(CatalogPipelineParameterKind.TradeSelection,draft.Selection.ParameterSetId,draft.Selection.Version,draft.Selection.SchemaVersion,TradeSelectionPolicy.Serialize(draft.Selection),TradeSelectionPolicy.Hash(draft.Selection));
            Add(CatalogPipelineParameterKind.OrderComposition,draft.Construction.ParameterSetId,draft.Construction.Version,draft.Construction.SchemaVersion,draft.Construction.Serialize(),draft.Construction.Hash());
            Add(CatalogPipelineParameterKind.RiskManagement,draft.Risk.ParameterSetId,draft.Risk.Version,draft.Risk.SchemaVersion,draft.Risk.Serialize(),draft.Risk.Hash());
            var definitions=draft.Definitions.Select(n=>new StoredStrategyCatalogDefinition(StrategyCatalogValidation.Freeze(n),StrategyCatalogValidation.ContentHash(n),CatalogLifecycleStatus.Published,frozenAtUtc.AddDays(-2),"SyntheticControlled.DeclaredNormalFactory",frozenAtUtc.AddDays(-2),"SyntheticControlled.DeclaredNormalFactory",null,null)).ToArray();
            var graph=new StrategyCatalogSnapshot(draft.Activation.DeploymentKeys.Single(),frozenAtUtc,definitions,SelectionCatalogTransport.GraphHash(draft.Activation.DeploymentKeys.Single(),definitions));
            var database=PreparedPolicyReadProxy.Create<IConfigurationDbContext>((method,args)=>method.Name switch{
                "GetEffectiveTradeSelectionVersionAsync"=>Task.FromResult(new ResolvedTradeSelectionParameterSet(draft.Selection,TradeSelectionPolicy.Hash(draft.Selection),ConfigurationParameterSetStatus.Published,frozenAtUtc.AddDays(-2),null)),
                "GetSelectionPipelinePolicyAsync"=>Task.FromResult<SelectionPipelinePolicySnapshot?>(policies[(Guid)args![1]!]),
                _=>throw new NotSupportedException("IM.POLICY.UNDECLARED_INPUT_READ: "+method.Name)});
            var reader=PreparedPolicyReadProxy.Create<IStrategyDeploymentReader>((method,args)=>method.Name=="ReadPublishedAsync"?Task.FromResult(graph):throw new NotSupportedException("IM.POLICY.UNDECLARED_GRAPH_READ: "+method.Name));
            var prepId=new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("IM.DeclaredPolicyPreparation.v1/"+runId.ToString("D")+"/"+target)).AsSpan(0,16));
            var binding=await new StrategySelectionUniverseResolver(database,reader).ResolveAsync(draft.Activation,prepId,1,prepId,frozenAtUtc,validUntilUtc,recipe.ValueDate,token).ConfigureAwait(false);
            var market=EsDailyMarketPermission.Create(rootReference,EsDailyPolicyIds.For(parameter.Kind));
            var actual=EsDailySnapshotWorkflowConfiguration.ProjectResolved(basis,parameter,binding,new(){Parameters=market,PayloadSha256=MarketConditionAssessmentHash.Parameters(market)},
                declared.Portfolio,rootReference.PayloadSha256,2,EsDailyParameterScopeModel.Create(recipe.AccountAlias,recipe.FundId,recipe.PortfolioId).ToString()!,recipe.ValueDate,0,limits,funding,token);
            // This policy-only preparation supplies no actual-fill ATR readiness. Locked-entry-threshold exits need none.
            actual=FinancialPreparedSelectedExitConfiguration.Apply(snapshot,actual,false,limits);
            var projectedCatalog=actual.Catalog?.Value??throw new InvalidDataException("IM.POLICY.PROJECTED_CATALOG_ABSENT");
            if(projectedCatalog.StrategyId.Value!=capturedCatalog.StrategyId.Value||projectedCatalog.DeploymentId.Value!=capturedCatalog.DeploymentId.Value||
                projectedCatalog.VariantId.Value!=capturedCatalog.VariantId.Value||projectedCatalog.CapabilitySha256.Value!=capturedCatalog.CapabilitySha256.Value)
                throw new InvalidDataException("IM.POLICY.NORMAL_GRAPH_DIFFERS_FROM_CAPTURE");
            // Exact expiry/reference is immutable supplied market-reference data, not a code-owned declaration.
            // Preserve only that source field; all other construction settings come from the normal projection above.
            var expiry=basis.ConstructionSettings.Value?.Items.SingleOrDefault(i=>i.Name=="ContractLastTradingNs")??throw new InvalidDataException("IM.POLICY.EXACT_EXPIRY_INPUT_REQUIRED");
            var config=actual.Configuration!.Value!;var settings=config.ConstructionSettings.Value!;
            var configField=actual.Configuration with{Value=config with{ConstructionSettings=config.ConstructionSettings with{Value=settings with{Items=settings.Items.Where(i=>i.Name!="ContractLastTradingNs").Append(expiry).ToImmutableArray()}}}};
            actual=actual with{Configuration=configField,Extensions=actual.Extensions.SetItem("ES.Daily.FutureDefinition.v1",snapshot.Extensions["ES.Daily.FutureDefinition.v1"])};
            var result=snapshot with{SnapshotHash=null,Configuration=actual.Configuration!,Catalog=actual.Catalog!,Extensions=snapshot.Extensions.SetItems(actual.Extensions)};
            result=result with{SnapshotHash=EsDailySnapshotWire.Hash(result,limits)};
            targets.Add(target,actual);bindings.Add(target,result);
        }
        return new("SyntheticControlled","Normal ResearchPreparationInputs.Author + EsDailyExecutionCatalog.Create + StrategySelectionUniverseResolver + EsDailySnapshotWorkflowConfiguration.ProjectResolved + SelectedExit.Apply",false,targets.ToImmutable(),bindings.ToImmutable());
    }
    static string Text(EsDailyCanonicalValue.Map map,string key)=>map.Entries.Single(p=>p.Key==key).Value is EsDailyCanonicalValue.String text?text.Value:throw new InvalidDataException("IM.POLICY.TEXT_REQUIRED: "+key);
}

/// <summary>Only the exact read methods used by the existing normal resolver are supported; no external fallback.</summary>
public class PreparedPolicyReadProxy:DispatchProxy
{
    Func<MethodInfo,object?[]?,object?> action=null!;
    protected override object? Invoke(MethodInfo? method,object?[]? args)=>action(method!,args);
    public static T Create<T>(Func<MethodInfo,object?[]?,object?> read)where T:class
    {var proxy=DispatchProxy.Create<T,PreparedPolicyReadProxy>();((PreparedPolicyReadProxy)(object)proxy).action=read;return proxy;}
}
