using MessagePack;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

/// <summary>Normalized broker/financial evidence from the existing observation owners, adopted through a command.</summary>
[MessagePackObject]
public sealed record EsDailyExposureEvidence
{
    [Key(0)] public long SnapshotRevision { get; init; }
    [Key(1)] public long BrokerOwnerEpoch { get; init; }
    [Key(2)] public DateTime ObservedAtUtc { get; init; }
    [Key(3)] public int SignedPosition { get; init; }
    [Key(4)] public int TradeId { get; init; }
    [Key(5)] public Guid PositionGeneration { get; init; }
    /// <summary>Resolved effects reflected in this position, never merely an order visible as still working.</summary>
    [Key(6)] public Guid[] CoveredSubmissionIds { get; init; } = [];
    [Key(7)] public decimal ConfirmedCash { get; init; }
    [Key(8)] public bool CoverageComplete { get; init; }
    [Key(9)] public string Contract { get; init; } = string.Empty;
}
