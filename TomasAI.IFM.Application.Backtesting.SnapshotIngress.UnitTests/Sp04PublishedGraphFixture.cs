using NSubstitute;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Canonical;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Strategy.StrategyCatalog;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Configuration;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.TradeSelection;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
internal static class Sp04PublishedGraphFixture
{
 internal static void Configure(IConfigurationDbContext database,IStrategyDeploymentReader reader,ParameterSetVersion root,DateTime at,IReadOnlyDictionary<EsDailyStrategyKind,EsDailyExecutionDraft> drafts)
 {
  foreach(var pair in drafts){var d=pair.Value;var a=d.Activation;
   database.GetEffectiveTradeSelectionActivationAsync(a.ParameterSetId,a.Version,a.Hash(),Arg.Any<DateTime>(),Arg.Any<CancellationToken>()).Returns(a);
   var selectionHash=TradeSelectionPolicy.Hash(d.Selection);
   database.GetEffectiveTradeSelectionVersionAsync(d.Selection.ParameterSetId,d.Selection.Version,selectionHash,Arg.Any<DateTime>(),Arg.Any<CancellationToken>()).Returns(new ResolvedTradeSelectionParameterSet(d.Selection,selectionHash,ConfigurationParameterSetStatus.Published,at.AddDays(-1),null));
   var source=d.Definitions.Select(n=>new StoredStrategyCatalogDefinition(StrategyCatalogValidation.Freeze(n),StrategyCatalogValidation.ContentHash(n),CatalogLifecycleStatus.Published,at.AddDays(-2),"fixture",at.AddDays(-1),"fixture",null,null)).ToArray();
   var graph=new StrategyCatalogSnapshot(a.DeploymentKeys.Single(),at,source,SelectionCatalogTransport.GraphHash(a.DeploymentKeys.Single(),source));
   reader.ReadPublishedAsync(database,graph.Deployment,Arg.Any<DateTime>(),Arg.Any<CancellationToken>()).Returns(graph);
   void Policy(CatalogPipelineParameterKind kind,Guid id,int version,int schema,string payload,string hash)=>database.GetSelectionPipelinePolicyAsync(kind,id,version,Arg.Any<CancellationToken>()).Returns(new SelectionPipelinePolicySnapshot{Kind=kind,Id=id,Version=version,SchemaVersion=checked((short)schema),PayloadJson=payload,PayloadSha256=hash,Status=CatalogLifecycleStatus.Published,EffectiveFromUtc=at.AddDays(-1)});
   Policy(CatalogPipelineParameterKind.TradeSelection,d.Selection.ParameterSetId,d.Selection.Version,d.Selection.SchemaVersion,TradeSelectionPolicy.Serialize(d.Selection),selectionHash);
   Policy(CatalogPipelineParameterKind.OrderComposition,d.Construction.ParameterSetId,d.Construction.Version,d.Construction.SchemaVersion,d.Construction.Serialize(),d.Construction.Hash());
   Policy(CatalogPipelineParameterKind.RiskManagement,d.Risk.ParameterSetId,d.Risk.Version,d.Risk.SchemaVersion,d.Risk.Serialize(),d.Risk.Hash());
   var market=EsDailyMarketPermission.Create(new(root.Reference.SetId,root.Reference.Version,root.Reference.ComponentCode,root.Reference.PayloadSha256),EsDailyPolicyIds.For(pair.Key));
   database.GetEffectiveMarketConditionAssessmentAsync(Arg.Any<DateTime>(),market.MarketProfileId,"ES",market.TargetHorizon,Arg.Any<CancellationToken>()).Returns(new ResolvedMarketConditionAssessmentParameterSet(market,MarketConditionAssessmentHash.Parameters(market),at.AddDays(-1),ConfigurationParameterSetStatus.Published));
  }
 }
}
