namespace TomasAI.IFM.Application.TradeBroker.Contracts;

/// <summary>Metadata only: discovers the current fence without changing it or claiming order-history coverage.</summary>
public sealed record BrokerSubmissionOwnership(string AccountAlias, long OwnerEpoch, long BrokerGeneration,
    long CommitRevision, bool ExclusiveOwnerActive, DateTime ObservedAtUtc);

public sealed record BrokerSubmissionRecoveryRequest(string AccountAlias, long ExpectedOwnerEpoch,
    long LastDurableCommitRevision, int MaximumRecords)
{
    /// <summary>Persist this off-path before requesting a new fence; reuse it if the reply is lost.</summary>
    public Guid RecoveryOperationId { get; init; } = Guid.NewGuid();
}

public sealed record BrokerRecoveredSubmission(BrokerOrderRequest Request, BrokerSubmissionIdentity? Identity,
    int Revision, int FilledUnits, bool Filled, bool Cancelled);

/// <summary>Atomic account snapshot and full retained history; OwnerEpoch fences all older acknowledged submissions.</summary>
public sealed record BrokerSubmissionRecovery(string AccountAlias, long OwnerEpoch, long BrokerGeneration,
    long CommitRevision, long ObservationSequence, BrokerAccountSnapshot Account,
    BrokerRecoveredSubmission[] Orders, BrokerObservation[] Observations,
    BrokerSubmissionIdentity[] Identities, BrokerDispatchReceipt[] Receipts);
