using MessagePack;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

[MessagePackObject]
public sealed record EsDailyStandingGrantRetirementRequest
{
    [Key(0)] public Guid GrantId { get; init; }
    [Key(1)] public long ExpectedBrokerOwnerEpoch { get; init; }
    [Key(2)] public long MinimumBrokerCommitRevision { get; init; }
    [Key(3)] public int MaximumRecoveryRecords { get; init; } = 100_000;
    [Key(4)] public string Reason { get; init; } = string.Empty;
}
