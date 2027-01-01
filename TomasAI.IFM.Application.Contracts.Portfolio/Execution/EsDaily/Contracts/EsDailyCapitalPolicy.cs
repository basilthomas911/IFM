using MessagePack;
namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

/// <summary>Explicit paper-only capital policy, pinned in the committed grant. Null retains legacy authority.</summary>
[MessagePackObject]
public sealed record EsDailyCapitalPolicy
{
    public const string StoneXVersion = "StoneX.Capped15.Buffered.v1";
    [Key(0)] public string Version { get; init; } = StoneXVersion;
    [Key(1)] public int MaximumContracts { get; init; } = 15;
    [Key(2)] public decimal AllocationPerContract { get; init; } = 15000m;
    [Key(3)] public decimal InitialMarginPerContract { get; init; } = 1450m;
    [Key(4)] public decimal MaintenancePerContract { get; init; } = 1450m;
    [Key(5)] public decimal TargetBufferFraction { get; init; } = .10m;
    [Key(6)] public decimal WarningBufferFraction { get; init; } = .05m;
    [Key(7)] public decimal CommissionPerSide { get; init; } = 2.19m;
    [Key(8)] public decimal SlippagePerSide { get; init; } = 12.50m;
    [IgnoreMember, System.Text.Json.Serialization.JsonIgnore] public bool IsQualifiedPaperPolicy => Version == StoneXVersion && MaximumContracts == 15 &&
        AllocationPerContract == 15000m && InitialMarginPerContract == 1450m && MaintenancePerContract == 1450m &&
        TargetBufferFraction == .10m && WarningBufferFraction == .05m && CommissionPerSide == 2.19m && SlippagePerSide == 12.50m;
}
