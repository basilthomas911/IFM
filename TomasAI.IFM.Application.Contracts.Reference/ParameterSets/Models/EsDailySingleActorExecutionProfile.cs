using MessagePack;

namespace TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

/// <summary>Explicit opt-in ES/Daily emulator submission profile. Publishing never starts an execution owner.</summary>
[MessagePackObject]
public sealed record EsDailySingleActorExecutionProfile
{
    [Key(0)] public int Version { get; init; } = 1;
    [Key(1)] public bool Enabled { get; init; }
    [Key(2)] public Guid GrantId { get; init; }
    [Key(3)] public Guid OwnerGeneration { get; init; }
    [Key(4)] public long MinimumGrantRevision { get; init; }
    [Key(5)] public string ExactContract { get; init; } = string.Empty;
    [Key(6)] public string PolicyManifestHash { get; init; } = string.Empty;
    [Key(7)] public long PublishedPolicySourceEventId { get; init; }
    [Key(8)] public int IdentifierBlocksPerPool { get; init; } = 4;
    [Key(9)] public int IdentifierLowWatermark { get; init; } = 100;
    [Key(10)] public int SourceOutputSlots { get; init; } = 64;
    [Key(11)] public int MaximumConsumedIntents { get; init; } = 4096;
    [Key(12)] public int MaximumEvidenceAgeMilliseconds { get; init; } = 2000;
    [Key(13)] public int AcknowledgmentSoftDeadlineMilliseconds { get; init; } = 250;
    [Key(14)] public int OwnerStallDeadlineSeconds { get; init; } = 5;
    [Key(15)] public int ShutdownDeadlineSeconds { get; init; } = 10;
    [Key(16)] public int BrokerRecoveryMaximumRecords { get; init; } = 100_000;
    [Key(17)] public int GateToBrokerOptimizationTargetMicroseconds { get; init; } = 250;
    [Key(18)] public int AcknowledgmentContractVersion { get; init; } = 1;
    [Key(19)] public int RecoveryContractVersion { get; init; } = 1;
}
