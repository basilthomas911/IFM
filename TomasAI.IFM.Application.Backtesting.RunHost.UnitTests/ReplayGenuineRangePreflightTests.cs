using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Sessions;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Opt-in original local archive coverage, not a trading/startup proof.
/// No actors, database, funding command or causal market frame is admitted.</summary>
public sealed class ReplayGenuineRangePreflightTests
{
    sealed class OriginalArchiveFactAttribute : FactAttribute
    {
        public OriginalArchiveFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("IFM_TEST_GENUINE_RANGE_INVOCATION") is not { Length: > 0 })
                Skip = "Requires an explicitly selected retained genuine source/preset invocation.";
        }
    }

    [OriginalArchiveFact]
    public async Task OriginalThreeSessionSourcesPassTheFullOfflinePreflightBeforeAnyBusinessStartup()
    {
        var invocation = JsonSerializer.Deserialize<BacktestingWorkerInvocation>(await File.ReadAllBytesAsync(
            Environment.GetEnvironmentVariable("IFM_TEST_GENUINE_RANGE_INVOCATION")!))!;
        var source = await ReplayFrozenSessionSource.ReadAsync(invocation.SourceManifestPath, default);
        var presetBytes = await File.ReadAllBytesAsync(invocation.StrategyPresetPath);
        Assert.Equal(invocation.Input.StrategyPresetSha256, Convert.ToHexStringLower(SHA256.HashData(presetBytes)));
        var preset = JsonSerializer.Deserialize<ReplayApplicationPreset>(presetBytes)!;
        var calendar = new CmeFuturesMarketSessionCalendar(); var identity = new ReplayGeneration(Guid.NewGuid(), 1);
        var slices = source.Sessions.Select((dataset, index) => new ReplaySessionSlice(index + 1, Guid.NewGuid(),
            calendar.GetSession(dataset.ValueDate), dataset)).ToArray();
        var plan = new ReplaySessionPlan(1, "ES.Daily.EmulatorResearch.v1", identity, invocation.Input.StartDate,
            invocation.Input.EndDateInclusive, invocation.Input.StrategyPresetSha256,
            new(preset.FinancialRecipe.AccountAlias, preset.FinancialRecipe.PortfolioId, preset.FinancialRecipe.FundId,
                "USD", invocation.Input.InitialCapitalUsd, preset.FuturesCashPolicy),
            [EsDailyStrategyKind.MorningBull, EsDailyStrategyKind.AfternoonBullFade, EsDailyStrategyKind.AfternoonBearExtension],
            preset.HistoricalManifest, slices);
        var root = Path.Combine(Path.GetTempPath(), "ifm-original-source-preflight-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await using var native = new BacktestingFileReplayProcess(source.First.ReplayExecutable!, root, identity.RunId,
                identity.Generation, slices[0].SessionEpoch, source.First.ValueDate, source.First.InitialHistoryStartUtc, preset.SourceReadBudget);
            var result = await new ReplaySessionPlanPreflight(calendar, native, native.ProjectDefinition, native.ProjectFuture)
                .ValidateAsync(plan, preset.SourceReadBudget, default);
            Assert.Equal(3, result.Sessions.Count);
            Assert.All(result.Sessions, session => Assert.True(session.Quotes.ExecutableQuoteFrames > 0));
            Assert.Equal(133, result.InitialHistoryValueDates.Count);
            Assert.False(result.RuntimeHandoffQualified); Assert.False(result.IndicatorReadinessQualified);
            Assert.False(result.HistoricalTradeRoundTripsQualified);
            var output = Environment.GetEnvironmentVariable("IFM_TEST_GENUINE_RANGE_REPORT");
            if (!string.IsNullOrEmpty(output)) await File.WriteAllBytesAsync(output, JsonSerializer.SerializeToUtf8Bytes(result));
        }
        finally { Directory.Delete(root, true); }
    }
}
