namespace TomasAI.IFM.Framework.TradeBroker.Contracts;

/// <summary>Frozen historical ES research economics. Preparation selects the session date once;
/// fills read these immutable values in RAM. This is not a current broker quote.</summary>
public static class ResearchIbkrCostProfile
{
    public const string Version = "Research.IBKR.LegacyDateFees.OneTickPerSide.SeparateCost.v1";
    public const decimal TickSize = .25m;
    public const decimal PointValue = 50m;
    public const decimal SlippagePerSideUsd = 12.50m;
    public static decimal FeePerSide(DateOnly sessionDate) => sessionDate == default
        ? throw new ArgumentException("An explicit research session date is required.", nameof(sessionDate))
        : sessionDate < new DateOnly(2026, 7, 1) ? 2.25m : 2.24m;
    public static decimal RoundTripCost(DateOnly sessionDate) => 2m * (FeePerSide(sessionDate) + SlippagePerSideUsd);
}
