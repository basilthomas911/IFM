namespace TomasAI.IFM.Framework.TradeBroker.Contracts;

/// <summary>Provider-neutral outbound execution and inbound order evidence.</summary>
public interface IFrameworkOrderExecutionBroker
{
    string AccountAlias { get; }
    long Generation { get; }
    bool SupportsAcknowledgedSubmissionRecovery => false;
    /// <summary>Read-only current-owner coverage. Does not advance the fence or certify absence under a new epoch.</summary>
    ValueTask<FrameworkSubmissionRecovery> ReadSubmissionCoverageAsync(long ownerEpoch, int maximumRecords, CancellationToken cancellationToken = default)
        => ValueTask.FromException<FrameworkSubmissionRecovery>(new NotSupportedException("Current-owner history is unavailable."));
    bool SupportsSubmissionOwnershipInspection => false;
    ValueTask<FrameworkSubmissionOwnership> ReadSubmissionOwnershipAsync(CancellationToken cancellationToken = default)
        => ValueTask.FromException<FrameworkSubmissionOwnership>(new NotSupportedException("Submission ownership inspection is unavailable."));
    ValueTask<FrameworkAcknowledgedSubmissionReceipt> SubmitAcknowledgedAsync(FrameworkOrderRequest request,
        FrameworkSubmissionIdentity identity, CancellationToken cancellationToken = default)
        => ValueTask.FromException<FrameworkAcknowledgedSubmissionReceipt>(new NotSupportedException("Acknowledged submission is unavailable."));
    ValueTask<FrameworkSubmissionRecovery> CaptureSubmissionRecoveryAsync(FrameworkSubmissionRecoveryRequest request,
        CancellationToken cancellationToken = default)
        => ValueTask.FromException<FrameworkSubmissionRecovery>(new NotSupportedException("Covered submission recovery is unavailable."));
    ValueTask ReleaseSubmissionOwnershipAsync(long ownerEpoch, CancellationToken cancellationToken = default)
        => ValueTask.FromException(new NotSupportedException("Submission ownership release is unavailable."));
    ValueTask<FrameworkDispatchReceipt> PlaceAsync(FrameworkOrderRequest request, CancellationToken cancellationToken = default);
    ValueTask<FrameworkDispatchReceipt> ModifyLimitAsync(FrameworkLimitUpdate request, CancellationToken cancellationToken = default);
    ValueTask<FrameworkDispatchReceipt> CancelAsync(FrameworkCancelRequest request, CancellationToken cancellationToken = default);
    ValueTask<FrameworkBrokerObservation[]> ReconcileAsync(string brokerOrderId, CancellationToken cancellationToken = default);
    ValueTask<int> PublishMarketQuoteAsync(FrameworkMarketQuote quote, CancellationToken cancellationToken = default);
    IAsyncEnumerable<FrameworkBrokerObservation> ObserveAsync(CancellationToken cancellationToken = default);
    bool HasRecoverableOrderObservations => false;
    ValueTask AcknowledgeOrderObservationAsync(Guid observationId, CancellationToken cancellationToken = default)
        => ValueTask.FromException(new NotSupportedException("Recoverable broker observations are unavailable."));
}
