using MessagePack;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

public enum EsDailyRecoveredIntentOrigin : byte { BrokerOrder, DefinitiveRefusal, AbsentUnderCompleteFence }

[MessagePackObject]
public sealed record EsDailyRecoveredIntent([property: Key(0)] Guid IntentId, [property: Key(1)] string ConsumptionKey,
    [property: Key(2)] string PayloadHash, [property: Key(3)] bool HasOriginalPayloadHash,
    [property: Key(4)] EsDailyExecutionHold? PendingHold, [property: Key(5)] EsDailyRecoveredIntentOrigin Origin);

/// <summary>Prepared by the qualified broker history owner, outside submission; never an instruction to resubmit.</summary>
[MessagePackObject]
public sealed record EsDailySubmissionRecoveryEvidence
{
    [Key(0)] public Guid RecoveryOperationId { get; init; }
    [Key(1)] public EsDailyExecutionGrant Grant { get; init; } = new();
    [Key(2)] public long BrokerOwnerEpoch { get; init; }
    [Key(3)] public long BrokerCommitRevision { get; init; }
    [Key(4)] public DateTime CapturedAtUtc { get; init; }
    [Key(5)] public bool CompleteHistoryAndOldOwnerExcluded { get; init; }
    [Key(6)] public EsDailyExposureEvidence Exposure { get; init; } = new();
    [Key(7)] public EsDailyRecoveredIntent[] Intents { get; init; } = [];
}
