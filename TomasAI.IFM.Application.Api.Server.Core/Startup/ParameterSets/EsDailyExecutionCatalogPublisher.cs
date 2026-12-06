using TomasAI.IFM.Domain.Reference.Configuration;
using TomasAI.IFM.Application.Storage;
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

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Idempotent effect of a committed initial deployment request; never runs at actor construction/startup.</summary>
public sealed class EsDailyExecutionCatalogPublisher(IDbContextFactory databases, IReferenceCommandApi catalog,
    IInstrumentDefinitionStore instruments, ILogger<EsDailyExecutionCatalogPublisher> logger)
{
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
        var effective=deployment.Request.Activation.RthOpenUtc.AddDays(-2);
        var db=databases.ConfigurationDb;
        foreach(var strategy in deployment.Request.Strategies)
        {
            var draft=EsDailyExecutionCatalog.Create(strategy.Kind,product.Id,product.Exchange);
            if(strategy.Workflow!=draft.Reference)throw new InvalidOperationException("ES_DAILY.EXECUTION_AUTHORING_REFERENCE_MISMATCH");
            async Task Policy(CatalogPipelineParameterKind kind, Guid id, string hash, Func<Task> create, StrategyParameterSetKind storage)
            {
                logger.LogInformation("ES/Daily deployment {Deployment}: publishing {Kind} policy {Policy}",deployment.Id,kind,id);
                var existing=await db.GetSelectionPipelinePolicyAsync(kind,id,1,token).ConfigureAwait(false);
                if(existing is null)
                {
                    await create().ConfigureAwait(false);
                    existing=await db.GetSelectionPipelinePolicyAsync(kind,id,1,token).ConfigureAwait(false);
                }
                if(existing?.PayloadSha256!=hash||existing.Status is not (CatalogLifecycleStatus.Draft or CatalogLifecycleStatus.Published))
                    throw new InvalidOperationException("ES_DAILY.EXECUTION_POLICY_CONTENT_CONFLICT");
                if(existing.Status==CatalogLifecycleStatus.Draft)await db.PublishQualifiedAsync(storage,id,1,effective,token).ConfigureAwait(false);
            }
            await Policy(CatalogPipelineParameterKind.TradeSelection,draft.Selection.ParameterSetId,TradeSelectionPolicy.Hash(draft.Selection),
                ()=>db.InsertTradeSelectionDraftAsync(draft.Selection,"ES Daily committed emulator deployment","ES Daily deployment",token),StrategyParameterSetKind.TradeSelection).ConfigureAwait(false);
            await Policy(CatalogPipelineParameterKind.OrderComposition,draft.Construction.ParameterSetId,draft.Construction.Hash(),
                ()=>db.InsertSelectionConstructionDraftAsync(draft.Construction,"ES Daily committed emulator deployment","ES Daily deployment",token),StrategyParameterSetKind.OrderComposition).ConfigureAwait(false);
            await Policy(CatalogPipelineParameterKind.RiskManagement,draft.Risk.ParameterSetId,draft.Risk.Hash(),
                ()=>db.InsertRiskManagementDraftAsync(draft.Risk,"ES Daily committed emulator deployment","ES Daily deployment",token),StrategyParameterSetKind.RiskManagement).ConfigureAwait(false);
            foreach(var definition in draft.Definitions)
            {
                logger.LogInformation("ES/Daily deployment {Deployment}: publishing catalog {Catalog}",deployment.Id,definition.Key);
                var hash=StrategyCatalogValidation.ContentHash(definition);
                var existing=await db.GetStrategyCatalogAsync(definition.Key,token).ConfigureAwait(false);
                if(existing is null)
                {
                    var result=await catalog.ExecuteStrategyCatalogAsync(new(EsDailyDeploymentCommands.Operation(deployment.Id,"execution-draft/"+definition.Key.Id),
                        CatalogCommandOperation.SaveDraft,Definition:definition),token).ConfigureAwait(false);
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
                ()=>db.InsertTradeSelectionActivationDraftAsync(draft.Activation,"ES Daily committed emulator deployment","ES Daily deployment",token),StrategyParameterSetKind.IntrinsicTimeStrategyWorkflow).ConfigureAwait(false);
        }
    }
}
