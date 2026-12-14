namespace TomasAI.IFM.Application.TradeBroker.Contracts;

/// <summary>Exactly one path owns executable quote delivery. Analytics/UI quote
/// notifications continue independently of this execution ingress choice.</summary>
public enum BrokerQuoteIngressOwner { DomainRealtime, NativeReplay }

/// <summary>The sole actor-facing order/account broker boundary.</summary>
public interface ITradeBroker
{
    IBrokerObservationReplayContext? ReplayObservationContext => null;
    BrokerQuoteIngressOwner QuoteIngressOwner => BrokerQuoteIngressOwner.DomainRealtime;
    BrokerEnvironment Environment { get; }
    string AccountAlias { get; }
    long Generation { get; }
    BrokerCapabilities Capabilities { get; }
    bool SupportsAcknowledgedSubmissionRecovery => false;
    /// <summary>Read-only current-owner coverage. Does not advance the fence or certify absence under a new epoch.</summary>
    ValueTask<BrokerSubmissionRecovery> ReadSubmissionCoverageAsync(long ownerEpoch, int maximumRecords, CancellationToken cancellationToken = default)
        => ValueTask.FromException<BrokerSubmissionRecovery>(new NotSupportedException("Current-owner history is unavailable."));
    bool SupportsSubmissionOwnershipInspection => false;
    ValueTask<BrokerSubmissionOwnership> ReadSubmissionOwnershipAsync(CancellationToken cancellationToken = default)
        => ValueTask.FromException<BrokerSubmissionOwnership>(new NotSupportedException("Submission ownership inspection is unavailable."));
    ValueTask<BrokerAcknowledgedSubmissionReceipt> SubmitAcknowledgedAsync(BrokerOrderRequest request,
        BrokerSubmissionIdentity identity, CancellationToken cancellationToken = default)
        => ValueTask.FromException<BrokerAcknowledgedSubmissionReceipt>(new NotSupportedException("Acknowledged submission is unavailable."));
    ValueTask<BrokerSubmissionRecovery> CaptureSubmissionRecoveryAsync(BrokerSubmissionRecoveryRequest request,
        CancellationToken cancellationToken = default)
        => ValueTask.FromException<BrokerSubmissionRecovery>(new NotSupportedException("Covered submission recovery is unavailable."));
    ValueTask ReleaseSubmissionOwnershipAsync(long ownerEpoch, CancellationToken cancellationToken = default)
        => ValueTask.FromException(new NotSupportedException("Submission ownership release is unavailable."));
    ValueTask<BrokerDispatchReceipt> PlaceAsync(BrokerOrderRequest request, CancellationToken cancellationToken = default);
    ValueTask<BrokerDispatchReceipt> ModifyLimitAsync(BrokerLimitUpdate request, CancellationToken cancellationToken = default);
    ValueTask<BrokerDispatchReceipt> CancelAsync(BrokerCancelRequest request, CancellationToken cancellationToken = default);
    ValueTask<BrokerObservation[]> ReconcileOrderAsync(string brokerOrderId, CancellationToken cancellationToken = default);
    ValueTask<BrokerAccountSnapshot> GetAccountSnapshotAsync(CancellationToken cancellationToken = default);
    ValueTask<BrokerAccountSnapshot> ResynchronizeAccountAsync(CancellationToken cancellationToken = default);
    ValueTask<int> PublishMarketQuoteAsync(BrokerMarketQuote quote, CancellationToken cancellationToken = default);
    IAsyncEnumerable<BrokerObservation> ObserveOrdersAsync(CancellationToken cancellationToken = default);
    /// <summary>Whether order observations resume from a durable publication cursor.</summary>
    bool HasRecoverableOrderObservations => false;
    /// <summary>Advance only after confirmed publication; duplicate acknowledgements are harmless.</summary>
    ValueTask AcknowledgeOrderObservationAsync(Guid observationId, CancellationToken cancellationToken = default)
        => ValueTask.FromException(new NotSupportedException("Recoverable broker observations are unavailable."));
    IAsyncEnumerable<BrokerObservation> ObserveAccountAsync(CancellationToken cancellationToken = default);
}
