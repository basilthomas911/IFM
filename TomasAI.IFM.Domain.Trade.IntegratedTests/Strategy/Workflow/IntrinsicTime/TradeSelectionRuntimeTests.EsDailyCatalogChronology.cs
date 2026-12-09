using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

namespace TomasAI.IFM.Domain.Trade.IntegratedTests.Strategy.Workflow.IntrinsicTime;

public sealed partial class TradeSelectionRuntimeTests
{
    /// <summary>Only these synthetic tests share this fixture-owned publication
    /// stream. A later controlled execution clock must not be overwritten by the
    /// next test's physical timestamp. This is publication metadata chronology,
    /// never a fabricated historical market observation or a production guard exemption.</summary>
    static async Task<DateTimeOffset> NextSyntheticInstrumentCatalogCompletionAsync(
        IInstrumentDefinitionStore definitions, DateTimeOffset authoredUtc, CancellationToken token)
    {
        var current = await definitions.GetSnapshotAsync(token);
        return current is not null && current.CompletedUtc >= authoredUtc.UtcDateTime
            ? new DateTimeOffset(current.CompletedUtc.AddTicks(1)) : authoredUtc;
    }

    [Fact]
    public async Task EsDaily_synthetic_future_clock_roundtrip_then_physical_clock_deployment_preserves_catalog_chronology()
    {
        // Execute both real fixture publication paths in the formerly failing
        // order. The existing explicit month-rollover scenario advances the
        // synthetic execution date before the deployment fixture authors now.
        await EsDaily_committed_strategy_automatically_opens_and_closes_one_emulator_contract(
            EsDailyStrategyKind.MorningBull, "MonthRollover", false);
        await RunEsDailyDeploymentAsync(true, publishExecutionCatalog: true);
    }
}
