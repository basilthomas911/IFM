using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.RegimeDiscovery;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RegimeDiscovery.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Model;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailyFrozenRegimeTests
{
    [Theory]
    [InlineData(1, RegimeDirection.Up)]
    [InlineData(-1, RegimeDirection.Down)]
    public void Afternoon_cohort_retains_original_DC_indicator_times_and_direction(int direction, RegimeDirection expected)
    {
        var dc = new DateTime(2026, 11, 2, 15, 0, 0, DateTimeKind.Utc);
        var at = dc.AddHours(4);
        static long Ns(DateTime value) => (value.Ticks - DateTime.UnixEpoch.Ticks) * 100;
        var evidence = new EsDailyEntryEvidence
        {
            DecisionEventLogId = 81, SessionId = new(Guid.NewGuid(), new(2026, 11, 2), "ES20261218", "RawWithInitialBarCalibration.v1"),
            Decision = new() { Id = Guid.NewGuid(), Accepted = true, DcNs = Ns(dc), DcIndicators = new()
            { EmaEventLogId = 79, BarEndNs = Ns(dc.AddMinutes(-5)), PublishedNs = Ns(dc.AddSeconds(-1)),
                Ema20 = 6000 + direction, Ema50 = 6000, Ema200 = 6000 - direction } }
        };
        var snapshot = EsDailyFrozenRegime.Snapshot(evidence, at);
        var result = EmaStackRegimeCalculationModel.Calculate(new()
        {
            ParameterSet = RegimeDiscoveryParameterSet.CreateDefault(Guid.NewGuid(), Guid.NewGuid(), TimeFrameType.Daily),
            Snapshot = snapshot, ProducedAtUtc = at
        });
        Assert.Equal(expected, result.Decision.Direction);
        Assert.Equal(dc.AddMinutes(-5), result.MarketDataAsOfUtc);
        Assert.Equal(at, result.ProducedAtUtc);
        Assert.True(EsDailyFrozenRegime.Matches(evidence, result));
        Assert.False(EsDailyFrozenRegime.Matches(evidence, result with { MarketDataAsOfUtc = at }));
        Assert.Throws<ArgumentException>(() => EsDailyFrozenRegime.Snapshot(evidence with
            { Decision = evidence.Decision with { DcIndicators = evidence.Decision.DcIndicators with { PublishedNs = Ns(dc.AddSeconds(1)) } } }, at));
        var entry = EsDailyWorkflowEntry.Create(evidence, Guid.NewGuid());
        Assert.Equal(dc, entry.DcAtUtc); Assert.Null(entry.Atr); Assert.Null(entry.Morning);
        Assert.Same(evidence, entry.EsDaily); Assert.False(entry.Consumed);
    }
}
