using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using NSubstitute;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Canonical;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.TradeSelection;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class EsDailyExecutionCatalogTests
{
    [Theory]
    [InlineData(EsDailyStrategyKind.MorningBull,"CME")]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade,"CME")]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension,"CME")]
    [InlineData(EsDailyStrategyKind.MorningBull,"XCME")]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade,"XCME")]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension,"XCME")]
    public void Published_execution_graph_has_exact_policy_and_one_contract_emulator_limits(EsDailyStrategyKind kind,string exchange)
    {
        var draft=EsDailyExecutionCatalog.Create(kind,17,exchange);
        TradeSelectionPolicy.Validate(draft.Selection);draft.Construction.Serialize();draft.Risk.Validate();draft.Activation.Validate();
        Assert.Equal(EsDailyExecutionCatalog.Workflow(kind),draft.Reference);
        Assert.Equal(EsDailyPolicyIds.ExecutionDeployment(kind),draft.Reference.Deployment);
        Assert.Equal(1,draft.Risk.MaximumUnits);Assert.Equal("Emulator",draft.Risk.Environment);
        Assert.Equal(1,draft.Construction.MaximumLegs);
        var deployment=Assert.Single(draft.Definitions,d=>d.Key.Kind==StrategyCatalogKind.Deployment);
        Assert.Equal(17,Assert.Single(deployment.Products).ProductId);
        Assert.Equal(exchange,Assert.Single(deployment.Products).Exchange);
        var bound=Assert.Single(draft.Selection.VariantRules,r=>r.EsDailyPolicy==EsDailyPolicyIds.For(kind));
        Assert.Equal(kind==EsDailyStrategyKind.MorningBull?"Long":"Short",bound.Side);
        Assert.Equal(draft.Reference,EsDailyExecutionCatalog.Create(kind,18).Reference);
    }

    [Theory]
    [InlineData(EsDailyStrategyKind.MorningBull)]
    [InlineData(EsDailyStrategyKind.MorningBear)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension)]
    public void Version_two_uses_new_immutable_graph_and_preserves_legacy_authoring(EsDailyStrategyKind kind)
    {
        var legacy=EsDailyExecutionCatalog.Create(kind,17);
        var before=StrategyCatalogValidation.ContentHash(legacy.Definitions.Single(x=>x.Key.Kind==StrategyCatalogKind.Deployment));
        var policy=new TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement.EsDailyStopRiskPolicy(1,.01m,10,4);
        var current=EsDailyExecutionCatalog.Create(kind,17,stopRiskPolicy:policy,catalogVersion:2);
        Assert.All(current.Definitions,x=>Assert.Equal(2,x.Key.Version));
        Assert.Equal(2,current.Reference.Deployment.Version);Assert.Equal(2,current.Activation.Version);
        Assert.Equal(2,current.Selection.Version);Assert.Equal(2,current.Construction.Version);Assert.Equal(2,current.Risk.SchemaVersion);
        Assert.Equal(1,current.Construction.MinimumDaysToExpiry);Assert.Equal(120,current.Construction.MaximumDaysToExpiry);
        Assert.Equal(7,legacy.Construction.MinimumDaysToExpiry);Assert.Equal(90,legacy.Construction.MaximumDaysToExpiry);
        Assert.Equal(.01m,current.Risk.PerTradeRiskFraction);Assert.Equal(1,current.Risk.MaximumUnits);
        current.Risk.Validate();current.Activation.Validate();TradeSelectionPolicy.Validate(current.Selection);
        Assert.Equal(current.Reference,EsDailyExecutionCatalog.Workflow(kind,policy,2));
        Assert.Equal(before,StrategyCatalogValidation.ContentHash(EsDailyExecutionCatalog.Create(kind,17).Definitions.Single(x=>x.Key.Kind==StrategyCatalogKind.Deployment)));
        Assert.Throws<ArgumentException>(()=>EsDailyExecutionCatalog.Create(kind,17,catalogVersion:2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Version_two_draft_fences_existing_history_and_supports_a_new_fourth_family(bool existing)
    {
        var db=NSubstitute.Substitute.For<TomasAI.IFM.Application.Storage.ConfigurationDb.IConfigurationDbReadContext>();
        var definition=new StrategyCatalogDefinition {Key=new(StrategyCatalogKind.Family,Guid.NewGuid(),2),Code="Fixture",Name="Fixture"};
        var prior=definition with {Key=definition.Key with {Version=1}};
        db.GetStrategyCatalogAsync(prior.Key,default).Returns(existing?new StoredStrategyCatalogDefinition(prior,"hash",CatalogLifecycleStatus.Published,DateTime.UtcNow,"test",DateTime.UtcNow,"test",null,null):null);
        var id=new TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyDeploymentId(Guid.NewGuid());
        var command=await EsDailyExecutionCatalogPublisher.PrepareCatalogDraftAsync(db,id,definition,default);
        Assert.Equal(existing?1:0,command.ExpectedPreviousVersion);
        Assert.NotEqual(TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily.EsDailyDeploymentCommands.Operation(id,"execution-draft/"+definition.Key.Id),command.OperationId);
    }

    [Fact]
    public void Weekend_publication_is_effective_now_when_preparing_the_next_trading_day()
    {
        var now=new DateTime(2026,12,12,13,0,0,DateTimeKind.Utc);var monday=new DateTime(2026,12,14,14,30,0,DateTimeKind.Utc);
        Assert.Equal(now.AddMinutes(-1),EsDailyExecutionCatalogPublisher.EffectivePublicationUtc(monday,now));
    }
}
