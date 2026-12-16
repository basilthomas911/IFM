using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplayEsFundingPolicyPreflightTests
{
    static readonly DateTime At=new(2026,11,4,14,25,0,DateTimeKind.Utc);
    [Theory]
    [InlineData("ready",false)][InlineData("margin",false)][InlineData("fee",false)][InlineData("missing",false)][InlineData("future",false)][InlineData("hash",false)][InlineData("retired",false)]
    [InlineData("ready",true)][InlineData("margin",true)][InlineData("fee",true)][InlineData("missing",true)][InlineData("future",true)][InlineData("hash",true)][InlineData("retired",true)]
    [InlineData("duplicate",true)][InlineData("incomplete",true)][InlineData("opt-in",true)]
    public async Task Frozen_broker_schedule_must_match_the_exact_explicit_published_policy_roster(string scenario,bool four)
    {
        var catalog=Substitute.For<IConfigurationDbContext>();
        var kinds=four ? Enum.GetValues<EsDailyStrategyKind>() : EsDailyPolicyIds.LegacyKinds.ToArray();
        var published=kinds.Select(kind=>EsDailyExecutionCatalog.Create(kind,42,stopRiskPolicy:new(1,.02m,2,2))).ToArray();
        var definitions=published.Select(draft=>new StoredStrategyCatalogDefinition(draft.Definitions.Single(value=>value.Key.Kind==StrategyCatalogKind.Deployment),new('b',64),CatalogLifecycleStatus.Published,At.AddDays(-1),"test",At.AddDays(-1),"test",null,null)).ToArray();
        foreach(var draft in published)
        {
            var risk=draft.Risk;
            var snapshot=new SelectionPipelinePolicySnapshot{Kind=CatalogPipelineParameterKind.RiskManagement,Id=risk.ParameterSetId,Version=risk.Version,SchemaVersion=risk.SchemaVersion,
                PayloadJson=risk.Serialize(),PayloadSha256=risk.Hash(),Status=CatalogLifecycleStatus.Published,EffectiveFromUtc=At.AddDays(-1)};
            if(scenario=="future")snapshot=snapshot with{EffectiveFromUtc=At.AddTicks(1)};
            if(scenario=="hash")snapshot=snapshot with{PayloadSha256=new('d',64)};
            if(scenario=="retired")snapshot=snapshot with{RetiredAtUtc=At.AddSeconds(-1)};
            catalog.GetSelectionPipelinePolicyAsync(CatalogPipelineParameterKind.RiskManagement,risk.ParameterSetId,risk.Version,Arg.Any<CancellationToken>()).Returns(scenario=="missing"?null:snapshot);
        }
        if(scenario=="duplicate")definitions[^1]=definitions[0];
        if(scenario=="incomplete")definitions=definitions[..^1];
        var task=ReplayEsFundingPolicyPreflight.ValidateAsync(catalog,definitions,scenario=="margin"?24000:25000,scenario=="fee"?2:1,At,default,four && scenario!="opt-in");
        if(scenario=="ready")await task;else await Assert.ThrowsAsync<InvalidDataException>(()=>task);
        Assert.DoesNotContain(catalog.ReceivedCalls(),call=>call.GetMethodInfo().Name.StartsWith("Insert",StringComparison.Ordinal)||call.GetMethodInfo().Name.StartsWith("Publish",StringComparison.Ordinal));
    }
}
