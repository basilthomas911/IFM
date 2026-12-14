namespace TomasAI.IFM.Shared.EventModelActor.Contracts;

/// <summary>Accounts for process-local work queued before its parent completes.
/// This receipt does not represent durable storage or allow crash recovery.</summary>
public interface IReplayDeferredWorkTracker
{
    IReplayDeferredWork? RegisterDeferredWork(MessageOrigin? origin, string owner);
}

public interface IReplayDeferredWork
{
    void ConfirmAdmitted();
    /// <summary>Only after the queue has proved this item was never accepted.</summary>
    void RejectBeforeAdmission();
    /// <summary>A real dequeue also proves admission, closing its notification race.</summary>
    IDisposable EnterProcessingContext();
    void ConfirmCompleted();
    /// <summary>Faults replay waiters without acknowledging unfinished admitted work.</summary>
    void ReportFailure(Exception error);
}
