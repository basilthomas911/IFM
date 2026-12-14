using MessagePack;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

public enum EsDailySubmissionDisposition : byte { Accepted, Refused, Unresolved }
public enum EsDailyExecutionTransition : byte { Armed, Reserved, Accepted, Refused, Unresolved, Aborted, ExposureAdopted, Disarmed, RecoveryAdopted, GrantPrepared }

[MessagePackObject]
public sealed record EsDailyExecutionHold([property: Key(0)] Guid IntentId,
    [property: Key(1)] string ConsumptionKey, [property: Key(2)] string PayloadHash,
    [property: Key(3)] int OrderId, [property: Key(4)] int TradeId, [property: Key(5)] bool IsClosing,
    [property: Key(6)] int SignedQuantity, [property: Key(7)] EsDailySubmissionDisposition Disposition,
    [property: Key(8)] Guid DecisionId);
