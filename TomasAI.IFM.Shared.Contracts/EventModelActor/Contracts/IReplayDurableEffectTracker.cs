namespace TomasAI.IFM.Shared.EventModelActor.Contracts;

/// <summary>Registers deferred effects before their owning transaction can commit.
/// The original outbox/source transaction remains authoritative; this interface
/// neither writes business storage nor substitutes technical receipts for it.</summary>
public interface IReplayDurableEffectTracker
{
    IReplayStagedEffect? PrepareEffect(MessageOrigin? origin, string effectId, string payloadSha256);
    IReplayStagedEffect? ClaimCommittedEffect(MessageOrigin? origin, string effectId, string payloadSha256);
}

/// <summary>Explicit effect lifecycle. A failed/ambiguous commit stays pending.
/// ConfirmRolledBack requires a verified rollback, never an assumed outcome.</summary>
public interface IReplayStagedEffect
{
    void ConfirmCommitted();
    void ConfirmRolledBack();
    IDisposable EnterDispatchContext();
    void ConfirmDispatched();
}
