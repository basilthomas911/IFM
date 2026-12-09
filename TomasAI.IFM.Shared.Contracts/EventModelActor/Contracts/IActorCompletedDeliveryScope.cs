namespace TomasAI.IFM.Shared.EventModelActor.Contracts;

/// <summary>Trusted replay-admission proof that this exact current-frame
/// consumer delivery already finished handler, transport settlement and cleanup.
/// The transport must first verify unchanged original wire and destination plan.
/// Dispatch skips business processing but still performs normal ACK/cleanup.
/// An unfinished, foreign or unverified delivery must never return this marker.</summary>
public interface IActorCompletedDeliveryScope : IDisposable { }

/// <summary>Trusted same-frame batch disposition. Only these uncompleted original
/// message references need business handling; the dispatcher still settles and
/// cleans up every original transport delivery, including verified duplicates.</summary>
public interface IActorPendingDeliveryBatchScope : IDisposable
{
    /// <summary>Original admitted messages whose successful processing is still pending.</summary>
    IReadOnlyList<IActorMessage> PendingMessages { get; }
}
