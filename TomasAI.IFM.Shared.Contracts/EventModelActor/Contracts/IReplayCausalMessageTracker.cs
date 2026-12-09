namespace TomasAI.IFM.Shared.EventModelActor.Contracts;

/// <summary>Optional replay accounting at transport boundaries. All methods are
/// bounded and nonblocking; durable effect storage remains with its owning layer.</summary>
public interface IReplayCausalMessageTracker
{
    IReplayPublicationWork? PreparePublication(MessageOrigin? origin, ActorSubject source, string wireSha256);
    IReplayArrivalWork? AdmitPublication(MessageOrigin? origin, ActorSubject source, string wireSha256,
        IReadOnlyList<ActorSubject> destinations);
}

/// <summary>One immutable publication attempt identity. Failure retains work for
/// explicit retry or failed-run teardown; disposal cannot acknowledge it.</summary>
public interface IReplayPublicationWork
{
    void ConfirmPublished();
}

/// <summary>Frozen fan-out admission. Confirm only after all child admissions and
/// the corresponding transport acknowledgement have succeeded.</summary>
public interface IReplayArrivalWork
{
    void ConfirmAdmitted();
}

/// <summary>Invoked after actual handler, transport settlement and payload cleanup.
/// A failure must retain causal work for retry or explicit failed-run teardown.</summary>
public interface IActorMessageCompletionObserver
{
    void CompleteProcessing(IActorMessage message, bool succeeded);
}
