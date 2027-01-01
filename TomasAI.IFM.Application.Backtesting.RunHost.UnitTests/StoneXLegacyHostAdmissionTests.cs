using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Cold admission only: deliberately absent host dependencies must never be touched.</summary>
public sealed class StoneXLegacyHostAdmissionTests
{
    [Theory]
    [InlineData(null, 0)]
    [InlineData(null, 2)]
    [InlineData(null, 15)]
    [InlineData(EsDailyCapitalPolicy.StoneXVersion, 1)]
    [InlineData(EsDailyCapitalPolicy.StoneXVersion, 15)]
    public void Actual_recipe_profile_and_limit_reject_before_host_composition(string? profile, int maximumContracts)
    {
        var recipe = new ReplayPortfolioFinancialBaselineRecipe(1, Guid.NewGuid(), 101, 701, 1, 1, "Replay",
            new(0, 1, 1, 1, 1, 1, maximumContracts, 1), null!, default, default, default, default, "unused")
            { CapitalPolicyVersion = profile };
        var preset = new ReplayApplicationPreset(1, null!, recipe, "unused", null!, "unused", 0, 0, 0,
            default, default, default, default, default);
        // The actual constructor must read the recipe's cap; helper-only tests cannot prove this wiring.
        var error = Assert.Throws<InvalidDataException>(() =>
            new ReplayWorkerRun(null!, preset, (ReplayEsDataset)null!, null!));
        Assert.Equal(EsDailyLegacyRouteAdmission.UnsupportedReason, error.Message);
    }
}
