using MessagePack;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;

/// <summary>Explicit versioned authoring choice, without approved numeric defaults.
/// A stop-based admission budget is not a guaranteed bound on execution losses.</summary>
[MessagePackObject]
public sealed record EsDailyStopRiskPolicy([property: Key(0)] int Version, [property: Key(1)] decimal PerTradeRiskFraction,
    [property: Key(2)] decimal RoundTripCommissionUsd, [property: Key(3)] int ExecutionAllowanceTicks)
{
    public const string Basis = "ES.Daily.EntryStop.v1";
    public void Validate()
    {
        if (Version != 1 || PerTradeRiskFraction is <= 0 or > 1 || RoundTripCommissionUsd is < 0 or > 2000
            || ExecutionAllowanceTicks is < 0 or > 10000)
            throw new ArgumentException("RM.CONFIG.ES_DAILY_STOP_RISK_INVALID");
    }
}
