namespace TomasAI.IFM.Application.TradeBroker.Contracts;

/// <summary>Optional run-owned context for real deferred broker callbacks. A
/// successful send registers downstream work before releasing this callback.</summary>
public interface IBrokerObservationReplayContext
{
    bool ControlledAccountPublication => false;
    bool HasPendingAccountSnapshots => false;
    ValueTask WaitForAccountPublicationAsync(CancellationToken cancellationToken) =>
        ValueTask.FromException(new NotSupportedException("Controlled account publication is not configured."));
    IDisposable? EnterOrder(Guid observationId);
    void ConfirmOrderPublished(Guid observationId);
    void RestoreOrderPublicationOrigin(Guid observationId, object publication) { }
    IDisposable? EnterAccountSnapshot(long generation, long sourceSequence);
    void ConfirmAccountSnapshotPublished(long generation, long sourceSequence);
    void RestoreAccountPublicationOrigin(Guid snapshotId, object publication) { }
}
