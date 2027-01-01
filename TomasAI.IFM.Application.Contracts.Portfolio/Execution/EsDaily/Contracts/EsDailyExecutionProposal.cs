using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

public enum EsDailyExecutionPolicy : byte { MorningBull, MorningBear, AfternoonBullFade, AfternoonBearExtension }

/// <summary>Frozen, explicit producer values. No services, lazy lookups or financial permission are carried.</summary>
[MessagePackObject]
public sealed record EsDailyExecutionProposal
{
    [Key(0)] public Guid IntentId { get; init; }
    [Key(1)] public Guid DecisionId { get; init; }
    [Key(2)] public string ConsumptionKey { get; init; } = string.Empty;
    [Key(3)] public EsDailyExecutionPolicy Strategy { get; init; }
    [Key(4)] public string Contract { get; init; } = string.Empty;
    [Key(5)] public string RootSymbol { get; init; } = string.Empty;
    [Key(6)] public string Horizon { get; init; } = string.Empty;
    [Key(7)] public int SignedQuantity { get; init; }
    [Key(8)] public decimal LimitPrice { get; init; }
    [Key(9)] public DateTime ValidUntilUtc { get; init; }
    [Key(10)] public string PolicyHash { get; init; } = string.Empty;
    [Key(11)] public long BrokerOwnerEpoch { get; init; }
    [Key(12)] public long SnapshotRevision { get; init; }
    [Key(13)] public DateTime EvidenceAtUtc { get; init; }
    [Key(14)] public CapacityRequirements Requirements { get; init; } = new();
    [Key(15)] public CapacityRequirements IndependentlyDerivedRequirements { get; init; } = new();
    [Key(16)] public string PayloadHash { get; init; } = string.Empty;
    [Key(17)] public int ExistingTradeId { get; init; }
    [Key(18)] public Guid PositionGeneration { get; init; }
    [Key(19)] public long SourceOrdinal { get; init; }
    /// <summary>Bounded frozen calculation input; the Portfolio-owned evaluator supplies authority and published policy.</summary>
    [Key(20)] public byte[] RiskCalculationInput { get; init; } = [];
    [Key(21)] public EsDailyExecutionRiskEvidence? CalculatedRiskEvidence { get; init; }
    /// <summary>Actual latched close-owner decision; absent on legacy/opening proposals.</summary>
    [Key(22)] public EsDailyExecutionExitEvidence? ExitEvidence { get; init; }
}

[MessagePackObject]
/// <summary>Original owner decision time and contiguous monitor-delivery ordinal.
/// This ordinal is not the original archive/source coordinate; clock/fill-only decisions leave it null.</summary>
public sealed record EsDailyExecutionExitEvidence(
    [property: Key(0)] string Reason,
    [property: Key(1)] long ObservedNs,
    [property: Key(2)] long? SourceOrdinal);
