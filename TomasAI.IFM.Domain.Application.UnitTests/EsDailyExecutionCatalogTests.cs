using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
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
}
