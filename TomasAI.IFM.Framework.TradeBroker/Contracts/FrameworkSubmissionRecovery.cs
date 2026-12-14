namespace TomasAI.IFM.Framework.TradeBroker.Contracts;

public sealed record FrameworkSubmissionOwnership(string AccountAlias, long OwnerEpoch, long BrokerGeneration,
    long CommitRevision, bool ExclusiveOwnerActive, DateTime ObservedAtUtc);

/// <summary>Off-path, account-wide atomic recovery read with a durable old-submitter fence.</summary>
public sealed record FrameworkSubmissionRecoveryRequest(string AccountAlias, long ExpectedOwnerEpoch,
    long LastDurableCommitRevision, int MaximumRecords)
{
    public Guid RecoveryOperationId { get; init; } = Guid.NewGuid();
}

public sealed record FrameworkSubmissionRecoveryFence(FrameworkSubmissionRecoveryRequest Request,
    long OwnerEpoch, long CommitRevision);

public sealed record FrameworkRecoveredSubmission(FrameworkOrderRequest Request,
    FrameworkSubmissionIdentity? Identity, int Revision, int FilledUnits, bool Filled, bool Cancelled);

/// <summary>Full retained history, independent of the observation publication cursor. No truncated success result.</summary>
public sealed record FrameworkSubmissionRecovery(string AccountAlias, long OwnerEpoch, long BrokerGeneration,
    long CommitRevision, long ObservationSequence, FrameworkAccountSnapshot Account,
    FrameworkRecoveredSubmission[] Orders, FrameworkBrokerObservation[] Observations,
    FrameworkSubmissionIdentity[] Identities, FrameworkDispatchReceipt[] Receipts);
