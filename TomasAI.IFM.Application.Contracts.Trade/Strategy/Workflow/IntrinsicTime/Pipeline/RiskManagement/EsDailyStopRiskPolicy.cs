namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;

/// <summary>Explicit versioned authoring choice, without approved numeric defaults.
/// A stop-based admission budget is not a guaranteed bound on execution losses.</summary>
public sealed record EsDailyStopRiskPolicy(int Version, decimal PerTradeRiskFraction,
    decimal RoundTripCommissionUsd, int ExecutionAllowanceTicks)
{
    public const string Basis = "ES.Daily.EntryStop.v1";
    public void Validate()
    {
        if (Version != 1 || PerTradeRiskFraction is <= 0 or > 1 || RoundTripCommissionUsd is < 0 or > 2000
            || ExecutionAllowanceTicks is < 0 or > 10000)
            throw new ArgumentException("RM.CONFIG.ES_DAILY_STOP_RISK_INVALID");
    }
}
