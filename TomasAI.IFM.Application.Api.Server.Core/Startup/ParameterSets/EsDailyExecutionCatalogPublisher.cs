using TomasAI.IFM.Domain.Reference.Configuration;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Strategy.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.TradeSelection;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ServiceApi;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.ViewModels;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Configuration;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Canonical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Idempotent effect of a committed initial deployment request; never runs at actor construction/startup.</summary>
public sealed class EsDailyExecutionCatalogPublisher(IDbContextFactory databases, IReferenceCommandApi catalog,
    IInstrumentDefinitionStore instruments, ILogger<EsDailyExecutionCatalogPublisher> logger, IConfiguration? configuration = null, TimeProvider? clock = null)
{
    public static DateTime EffectivePublicationUtc(DateTime rthOpenUtc,DateTime nowUtc)
        => rthOpenUtc.AddDays(-2)<nowUtc.AddMinutes(-1)?rthOpenUtc.AddDays(-2):nowUtc.AddMinutes(-1);

    public static async Task<CatalogCommandRequest> PrepareCatalogDraftAsync(IConfigurationDbReadContext database,EsDailyDeploymentId deployment,
        StrategyCatalogDefinition definition,CancellationToken token)
    {
        var previous=definition.Key.Version>1?await database.GetStrategyCatalogAsync(definition.Key with {Version=definition.Key.Version-1},token).ConfigureAwait(false):null;
        var expected=previous?.Definition.Key.Version??0;
        var operation=definition.Key.Version==1?"execution-draft/"+definition.Key.Id
            :$"execution-draft/{definition.Key.Kind}/{definition.Key.Id}/{definition.Key.Version}/after/{expected}";
        return new(TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily.EsDailyDeploymentCommands.Operation(deployment,operation),
            CatalogCommandOperation.SaveDraft,Definition:definition,ExpectedPreviousVersion:expected);
    }

    /// <summary>Frozen isolated host authoring choice; ordinary auto-composition leaves legacy policy unchanged.</summary>
    public EsDailyStopRiskPolicy? StopRiskPolicy { get; init; }
    /// <summary>Read-only resume verification. A committed deployment receipt does
    /// not authorize assignment if its exact published market permissions disappeared.</summary>
    public async Task<bool> VerifyMarketPermissionsAsync(EsDailyDeploymentDefinition deployment, ParameterVersionRef portfolio, CancellationToken token)
    {
        var reference = new EsDailyParameterReference(portfolio.SetId, portfolio.Version, portfolio.ComponentCode, portfolio.PayloadSha256);
        foreach (var strategy in deployment.Request.Strategies)
        {
            try
            {
                _ = await EsDailyMarketPermission.ResolveAsync(databases.ConfigurationDb, reference,
                    EsDailyPolicyIds.For(strategy.Kind), deployment.Request.Activation.RthOpenUtc, token).ConfigureAwait(false);
            }
            catch (InvalidOperationException error) when (error.Message == "ES_DAILY.EXACT_PUBLISHED_MARKET_PERMISSION_REQUIRED")
            {
                return false;
            }
        }
        return true;
    }
    /// <summary>Runs only after the deployment has published its exact portfolio.
    /// Retries verify existing immutable content before publishing or reusing it.</summary>
    public async Task PublishMarketPermissionsAsync(EsDailyDeploymentDefinition deployment, ParameterVersionRef portfolio, CancellationToken token)
    {
        var reference = new EsDailyParameterReference(portfolio.SetId, portfolio.Version, portfolio.ComponentCode, portfolio.PayloadSha256);
        var db = databases.ConfigurationDb;
        var effective = EffectivePublicationUtc(deployment.Request.Activation.RthOpenUtc,(clock??TimeProvider.System).GetUtcNow().UtcDateTime);
        foreach (var strategy in deployment.Request.Strategies)
        {
            var expected = EsDailyMarketPermission.Create(reference, EsDailyPolicyIds.For(strategy.Kind));
            var hash = MarketConditionAssessmentHash.Parameters(expected);
            var existing = await db.GetMarketConditionAssessmentAsync(expected.ParameterSetId, expected.Version, token).ConfigureAwait(false);
            if (existing is null)
            {
                await db.InsertMarketConditionAssessmentDraftAsync(expected, "Explicit published ES/Daily market permission", "ES Daily deployment", token).ConfigureAwait(false);
                existing = await db.GetMarketConditionAssessmentAsync(expected.ParameterSetId, expected.Version, token).ConfigureAwait(false);
            }
            if (existing is null || existing.PayloadSha256 != hash
                || MarketConditionAssessmentHash.Parameters(existing.ParameterSet) != hash
                || existing.Status is not (ConfigurationParameterSetStatus.Draft or ConfigurationParameterSetStatus.Published))
                throw new InvalidOperationException("ES_DAILY.MARKET_PERMISSION_CONTENT_CONFLICT");
            if (existing.Status == ConfigurationParameterSetStatus.Draft)
                await db.PublishQualifiedAsync(StrategyParameterSetKind.MarketConditionAssessment,
                    expected.ParameterSetId, expected.Version, effective, token).ConfigureAwait(false);
            _ = await EsDailyMarketPermission.ResolveAsync(db, reference, EsDailyPolicyIds.For(strategy.Kind),
                deployment.Request.Activation.RthOpenUtc, token).ConfigureAwait(false);
        }
    }
    public async Task PublishAsync(EsDailyDeploymentDefinition deployment, CancellationToken token)
    {
        if (!deployment.Request.PublishExecutionCatalog) return;
        logger.LogInformation("ES/Daily deployment {Deployment}: reading instrument snapshot",deployment.Id);
        var snapshot=await instruments.GetSnapshotAsync(token).ConfigureAwait(false)
            ?? throw new InvalidOperationException("ES_DAILY.EXECUTION_INSTRUMENT_SNAPSHOT_REQUIRED");
        var products=(await instruments.GetSymbolsAsync(snapshot.Id,TradeStrategyFamilyType.Futures,token).ConfigureAwait(false))
            .Where(row=>row.Symbol=="ES"&&row.Currency=="USD"&&row.Exchange is "CME" or "XCME").ToArray();
        if(products.Length!=1)throw new InvalidOperationException("ES_DAILY.EXACT_ES_USD_CME_PRODUCT_REQUIRED");
        var product=products[0];
        logger.LogInformation("ES/Daily deployment {Deployment}: authoring execution graphs for product {Product} at {Exchange}",deployment.Id,product.Id,product.Exchange);
        var effective=EffectivePublicationUtc(deployment.Request.Activation.RthOpenUtc,(clock??TimeProvider.System).GetUtcNow().UtcDateTime);
        var db=databases.ConfigurationDb;
        foreach(var strategy in deployment.Request.Strategies)
        {
            var graphVersion = strategy.Workflow?.Deployment.Version ?? 1;
            var stopPolicy = StopRiskPolicy;
            if (graphVersion > 1 && stopPolicy is null)
                stopPolicy = configuration?.GetSection("EsDailyExecutionAuthoring:StopRiskPolicy").Get<EsDailyStopRiskPolicy>()
                    ?? throw new InvalidOperationException("ES_DAILY.EXPLICIT_STOP_RISK_AUTHORING_REQUIRED");
            var draft=EsDailyExecutionCatalog.Create(strategy.Kind,product.Id,product.Exchange,stopPolicy,graphVersion,
                deployment.Request.Portfolio.ContractCapitalPolicyVersion);
            draft=EsDailyExecutionPricingAuthoring.Apply(draft,
                configuration?.GetValue<decimal?>(EsDailyExecutionPricingAuthoring.ConfigurationKey));
            if(strategy.Workflow!=draft.Reference)throw new InvalidOperationException("ES_DAILY.EXECUTION_AUTHORING_REFERENCE_MISMATCH");
            async Task Policy(CatalogPipelineParameterKind kind, Guid id, string hash, Func<Task> create, StrategyParameterSetKind storage, int version = 1)
            {
                logger.LogInformation("ES/Daily deployment {Deployment}: publishing {Kind} policy {Policy}",deployment.Id,kind,id);
                var existing=await db.GetSelectionPipelinePolicyAsync(kind,id,version,token).ConfigureAwait(false);
                if(existing is null)
                {
                    await create().ConfigureAwait(false);
                    existing=await db.GetSelectionPipelinePolicyAsync(kind,id,version,token).ConfigureAwait(false);
                }
                if(existing?.PayloadSha256!=hash||existing.Status is not (CatalogLifecycleStatus.Draft or CatalogLifecycleStatus.Published))
                    throw new InvalidOperationException("ES_DAILY.EXECUTION_POLICY_CONTENT_CONFLICT");
                // Resume uses the original immutable effective boundary of any already-published dependency.
                if(existing.Status==CatalogLifecycleStatus.Published && existing.EffectiveFromUtc is {} priorEffective && priorEffective>effective)
                    effective=priorEffective;
                if(existing.Status==CatalogLifecycleStatus.Draft)await db.PublishQualifiedAsync(storage,id,version,effective,token).ConfigureAwait(false);
            }
            await Policy(CatalogPipelineParameterKind.TradeSelection,draft.Selection.ParameterSetId,TradeSelectionPolicy.Hash(draft.Selection),
                ()=>db.InsertTradeSelectionDraftAsync(draft.Selection,"ES Daily committed emulator deployment","ES Daily deployment",token),StrategyParameterSetKind.TradeSelection,draft.Selection.Version).ConfigureAwait(false);
            await Policy(CatalogPipelineParameterKind.OrderComposition,draft.Construction.ParameterSetId,draft.Construction.Hash(),
                ()=>db.InsertSelectionConstructionDraftAsync(draft.Construction,"ES Daily committed emulator deployment","ES Daily deployment",token),StrategyParameterSetKind.OrderComposition,draft.Construction.Version).ConfigureAwait(false);
            await Policy(CatalogPipelineParameterKind.RiskManagement,draft.Risk.ParameterSetId,draft.Risk.Hash(),
                ()=>db.InsertRiskManagementDraftAsync(draft.Risk,"ES Daily committed emulator deployment","ES Daily deployment",token),StrategyParameterSetKind.RiskManagement,draft.Risk.Version).ConfigureAwait(false);
            foreach(var definition in draft.Definitions)
            {
                logger.LogInformation("ES/Daily deployment {Deployment}: publishing catalog {Catalog}",deployment.Id,definition.Key);
                var hash=StrategyCatalogValidation.ContentHash(definition);
                var existing=await db.GetStrategyCatalogAsync(definition.Key,token).ConfigureAwait(false);
                if(existing is null)
                {
                    var draftRequest=await PrepareCatalogDraftAsync(db,deployment.Id,definition,token).ConfigureAwait(false);
                    var result=await catalog.ExecuteStrategyCatalogAsync(draftRequest,token).ConfigureAwait(false);
                    if(!result.Success)throw new InvalidOperationException("ES_DAILY.EXECUTION_CATALOG_DRAFT_FAILED: "+result.ErrorMessage);
                }
                var wait=System.Diagnostics.Stopwatch.StartNew();
                while((existing=await db.GetStrategyCatalogAsync(definition.Key,token).ConfigureAwait(false)) is null)
                { if(wait.Elapsed>TimeSpan.FromSeconds(30))throw new TimeoutException("ES Daily catalog draft projection.");await Task.Delay(50,token).ConfigureAwait(false); }
                if(existing.ContentHash!=hash)throw new InvalidOperationException("ES_DAILY.EXECUTION_CATALOG_CONTENT_CONFLICT");
                if(existing.Status==CatalogLifecycleStatus.Draft)
                {
                    var result=await catalog.ExecuteStrategyCatalogAsync(new(EsDailyDeploymentCommands.Operation(deployment.Id,"execution-publish/"+definition.Key.Id),
                        CatalogCommandOperation.Publish,Key:definition.Key,ExpectedHash:hash,EffectiveUtc:effective),token).ConfigureAwait(false);
                    if(!result.Success)throw new InvalidOperationException("ES_DAILY.EXECUTION_CATALOG_PUBLICATION_FAILED: "+result.ErrorMessage);
                }
                while((await db.GetStrategyCatalogAsync(definition.Key,token).ConfigureAwait(false))?.Status!=CatalogLifecycleStatus.Published)
                { if(wait.Elapsed>TimeSpan.FromSeconds(30))throw new TimeoutException("ES Daily catalog publication projection.");await Task.Delay(50,token).ConfigureAwait(false); }
            }
            await Policy(CatalogPipelineParameterKind.IntrinsicTimeStrategyWorkflow,draft.Activation.ParameterSetId,draft.Activation.Hash(),
                ()=>db.InsertTradeSelectionActivationDraftAsync(draft.Activation,"ES Daily committed emulator deployment","ES Daily deployment",token),StrategyParameterSetKind.IntrinsicTimeStrategyWorkflow,draft.Activation.Version).ConfigureAwait(false);
        }
    }
}
