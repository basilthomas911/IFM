using System.Collections.Immutable;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;

public sealed class SnapshotStopArithmeticTests
{
    static ImmutableArray<RiskLegInput> Legs(int side) => [new("ES-current-contract", "ES-current-contract", true, false, 0, side, 50, 6000, 0, 0, 0, 1, 0, 0, 0)];
    static RiskSizingPolicy Policy => new(TimeFrameType.Daily, 1, .05m, EsDailyStopRiskPolicy.Basis, 7m, 1);

    [Theory]
    [InlineData(1, 10, 527)]
    [InlineData(-1, 40, 2027)]
    public void Frozen_stop_charge_includes_full_stop_fees_allowance_and_reserve(int side, decimal stop, decimal expected)
    {
        var result = EsDailyStopRiskModel.CalculateSnapshotStop(Legs(side), side * 6000m, 3.5m, 3.5m,
            7.5m, stop * 50 + 3.5m, 60000m, Policy, stop);
        Assert.Equal(expected, result.LossCharge);
        Assert.Equal(stop, result.InitialTrailingStopDistance);
        Assert.Equal(7m, result.RoundTripCommissionUsd);
        Assert.Equal(12.5m, result.ExecutionAllowanceUsd);
        Assert.Equal(EsDailyStopRiskPolicy.Basis, result.LossBasis);
        Assert.Equal(3.5m, result.ComposerFeeReserve);
    }

    [Fact] public void Stop_charge_does_not_erase_independent_stress_disclosure()
    {
        var legs = Legs(1);
        var before = RiskUnitModel.Calculate(legs, 6000, 3.5m, 7.5m, 503.5m, 60000);
        var after = EsDailyStopRiskModel.CalculateSnapshotStop(legs, 6000, 3.5m, 3.5m, 7.5m, 503.5m, 60000, Policy, 10);
        Assert.Equal(before.MaximumLoss, after.MaximumLoss);
        Assert.Equal(before.ScenarioLoss, after.ScenarioLoss);
        Assert.Equal(before.SettlementCash, after.SettlementCash);
    }

    [Theory]
    [InlineData(10.1, 508.5)]
    [InlineData(10, 500)]
    public void Invalid_tick_or_planned_loss_is_not_accepted(double stop, double planned)
    {
        Assert.Throws<RiskCalculationException>(() => EsDailyStopRiskModel.CalculateSnapshotStop(Legs(1), 6000,
            3.5m, 3.5m, 7.5m, (decimal)planned, 60000, Policy, (decimal)stop));
    }
}
