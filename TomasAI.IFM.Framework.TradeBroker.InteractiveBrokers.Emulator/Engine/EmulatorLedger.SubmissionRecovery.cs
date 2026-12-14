using TomasAI.IFM.Framework.TradeBroker.Contracts;

namespace TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

public sealed partial class EmulatorLedger
{
    long submissionOwnerEpoch;
    long releasedSubmissionEpoch;
    int acknowledgedSubmissionDepth;
    readonly Dictionary<Guid, FrameworkSubmissionIdentity> submissionIdentities = [];
    readonly Dictionary<Guid, FrameworkSubmissionRecoveryFence> submissionRecoveryFences = [];

    /// <summary>One physical broker submission, with identity and acceptance committed atomically by the broker.</summary>
    public FrameworkAcknowledgedSubmissionReceipt SubmitAcknowledged(FrameworkOrderRequest request,
        FrameworkSubmissionIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);
        lock (_sync)
        {
            var result = Transact<FrameworkAcknowledgedSubmissionReceipt?>(() =>
            {
                if (identity.OwnerEpoch != submissionOwnerEpoch || submissionOwnerEpoch == 0 || identity.OwnerEpoch <= releasedSubmissionEpoch)
                {
                    if (submissionIdentities.TryGetValue(identity.OperationId, out var historicalIdentity) && historicalIdentity == identity &&
                        _operations.TryGetValue(identity.OperationId, out var historical) && historical.Hash == Fingerprint(request))
                        return historical.Receipt.Outcome == FrameworkDispatchOutcome.OutcomeUnknown ? null :
                            new(historical.Receipt.Outcome == FrameworkDispatchOutcome.AcceptedForDispatch, identity.OperationId,
                                request.BrokerOrderId, identity.OwnerEpoch, historical.Receipt.Category, historical.Receipt.RecordedAtUtc);
                    return Refused("EM.SUBMISSION.OWNER_FENCED");
                }
                if (request.AccountAlias != AccountAlias || identity.OperationId != request.OperationId ||
                    identity.OperationId == Guid.Empty || identity.DecisionId == Guid.Empty ||
                    string.IsNullOrWhiteSpace(identity.Lane) || identity.Lane.Length > 256 ||
                    string.IsNullOrWhiteSpace(identity.ConsumptionKey) || identity.ConsumptionKey.Length > 512 ||
                    identity.PortfolioId <= 0 || identity.FundId <= 0 || identity.OrderId <= 0 || identity.TradeId <= 0 ||
                    identity.GrantId == Guid.Empty || identity.GrantRevision <= 0)
                    return Refused("EM.SUBMISSION.IDENTITY_INVALID");
                // This profile requires a receipt now; it cannot mislabel scheduled replay enqueueing as acknowledgment.
                if (ReplayLatency != TimeSpan.Zero)
                    return Refused("EM.SUBMISSION.DEFERRED_ACK_UNSUPPORTED");
                if (submissionIdentities.TryGetValue(identity.OperationId, out var prior) && prior != identity)
                    return Refused("EM.SUBMISSION.IDENTITY_CONFLICT");
                if (prior is null && _operations.ContainsKey(identity.OperationId))
                    return Refused("EM.SUBMISSION.LEGACY_OPERATION_CONFLICT");
                submissionIdentities[identity.OperationId] = identity;
                FrameworkDispatchReceipt receipt;
                acknowledgedSubmissionDepth++;
                try { receipt = Place(request); }
                finally { acknowledgedSubmissionDepth--; }
                Persist();
                if (receipt.Outcome == FrameworkDispatchOutcome.OutcomeUnknown)
                    return null;
                return new FrameworkAcknowledgedSubmissionReceipt(receipt.Outcome == FrameworkDispatchOutcome.AcceptedForDispatch,
                    receipt.OperationId, receipt.BrokerOrderId, identity.OwnerEpoch, receipt.Category, receipt.RecordedAtUtc);

                FrameworkAcknowledgedSubmissionReceipt Refused(string category) =>
                    new(false, request.OperationId, request.BrokerOrderId, identity.OwnerEpoch, category, _clock.UtcNow);
            });
            return result ?? throw new SubmissionAcknowledgmentUnavailableException(
                "Emulator accepted and committed the order but deliberately withheld the initial outcome.");
        }
    }

    /// <summary>Off-path metadata read. A caller must still persist a request and obtain a fresh full-history fence.</summary>
    public FrameworkSubmissionOwnership ReadSubmissionOwnership()
    {
        lock (_sync)
        {
            RequireCommitted();
            return new(AccountAlias, submissionOwnerEpoch, _generation, _committed.CommitRevision,
                submissionOwnerEpoch > releasedSubmissionEpoch, _clock.UtcNow);
        }
    }

    /// <summary>Durably fences previous acknowledged-submission epochs, then captures full committed account history.</summary>
    public FrameworkSubmissionRecovery CaptureSubmissionRecovery(FrameworkSubmissionRecoveryRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_sync)
        {
            Transact(() =>
            {
                if (request.RecoveryOperationId == Guid.Empty) throw new ArgumentException("A durable recovery operation identity is required.");
                if (submissionRecoveryFences.TryGetValue(request.RecoveryOperationId, out var prior))
                {
                    if (prior.Request != request || prior.OwnerEpoch != submissionOwnerEpoch)
                        throw new InvalidOperationException("EM.RECOVERY.OPERATION_CONFLICT_OR_SUPERSEDED");
                    ValidateRecoveryCoverage(request);
                    return true;
                }
                if (request.AccountAlias != AccountAlias || request.ExpectedOwnerEpoch != submissionOwnerEpoch ||
                    request.LastDurableCommitRevision < 0 || request.LastDurableCommitRevision > _commitRevision ||
                    request.MaximumRecords < 1)
                    throw new InvalidOperationException("EM.RECOVERY.IDENTITY_OR_FENCE_INVALID");
                ValidateRecoveryCoverage(request);
                if (submissionRecoveryFences.Count >= 4096) throw new InvalidOperationException("EM.RECOVERY.FENCE_CAPACITY");
                submissionOwnerEpoch = checked(submissionOwnerEpoch + 1);
                submissionRecoveryFences.Add(request.RecoveryOperationId,
                    new(request, submissionOwnerEpoch, checked(_committed.CommitRevision + 1)));
                Append("SubmissionRecoveryFence", AccountAlias, Guid.Empty);
                Persist();
                return true;
            });
            RequireCommitted();
            return ReadHistory();
        }
    }

    public FrameworkSubmissionRecovery ReadSubmissionCoverage(long ownerEpoch, int maximumRecords)
    {
        lock (_sync)
        {
            RequireCommitted();
            if (ownerEpoch != submissionOwnerEpoch || ownerEpoch <= releasedSubmissionEpoch ||
                maximumRecords is < 1 or > 1_000_000)
                throw new InvalidOperationException("EM.RECOVERY.CURRENT_OWNER_REQUIRED");
            ValidateRecoveryCoverage(new(AccountAlias, ownerEpoch, _committed.CommitRevision, maximumRecords));
            return ReadHistory();
        }
    }

    FrameworkSubmissionRecovery ReadHistory() =>
        new(AccountAlias, submissionOwnerEpoch, _generation, _committed.CommitRevision, _sequence,
                Snapshot(), [.. _orders.Values.Select(order => new FrameworkRecoveredSubmission(
                    order.Request with { Legs = [.. order.Request.Legs] },
                    submissionIdentities.GetValueOrDefault(order.Request.OperationId), order.Revision,
                    order.FilledStrategyUnits, order.Filled, order.Cancelled))], [.. _committed.Observations],
                [.. submissionIdentities.Values], [.. _committed.Operations.Select(operation => operation.Receipt)]);

    void RestoreSubmissionRecovery(EmulatorLedgerCheckpoint checkpoint)
    {
        if (checkpoint.SubmissionOwnerEpoch < 0) throw new InvalidDataException("Invalid submission owner epoch.");
        submissionOwnerEpoch = checkpoint.SubmissionOwnerEpoch;
        if (checkpoint.ReleasedSubmissionEpoch < 0 || checkpoint.ReleasedSubmissionEpoch > submissionOwnerEpoch)
            throw new InvalidDataException("Invalid released submission epoch.");
        releasedSubmissionEpoch = checkpoint.ReleasedSubmissionEpoch;
        submissionRecoveryFences.Clear();
        foreach (var fence in checkpoint.SubmissionRecoveryFences ?? [])
        {
            if (fence.Request.RecoveryOperationId == Guid.Empty || fence.Request.AccountAlias != AccountAlias ||
                fence.OwnerEpoch <= 0 || fence.OwnerEpoch > submissionOwnerEpoch ||
                fence.OwnerEpoch != fence.Request.ExpectedOwnerEpoch + 1 ||
                fence.CommitRevision <= 0 || fence.CommitRevision > checkpoint.CommitRevision ||
                !submissionRecoveryFences.TryAdd(fence.Request.RecoveryOperationId, fence))
                throw new InvalidDataException("Invalid persisted submission recovery fence.");
        }
        if (submissionRecoveryFences.Count != submissionOwnerEpoch ||
            submissionRecoveryFences.Values.Select(value => value.OwnerEpoch).Distinct().Count() != submissionOwnerEpoch)
            throw new InvalidDataException("Submission recovery epoch history is incomplete.");
        submissionIdentities.Clear();
        foreach (var identity in checkpoint.SubmissionIdentities ?? [])
        {
            if (identity.OwnerEpoch <= 0 || identity.OwnerEpoch > submissionOwnerEpoch || identity.OperationId == Guid.Empty ||
                !checkpoint.Operations.Any(operation => operation.OperationId == identity.OperationId) ||
                !submissionIdentities.TryAdd(identity.OperationId, identity))
                throw new InvalidDataException("Invalid persisted submission identity.");
        }
    }

    void ValidateRecoveryCoverage(FrameworkSubmissionRecoveryRequest request)
    {
        if (pendingReplayOperations.Count != 0) throw new InvalidOperationException("EM.RECOVERY.PENDING_REPLAY_OPERATIONS");
        if ((long)_orders.Count + _observations.Count + submissionIdentities.Count + _operations.Count > request.MaximumRecords)
            throw new InvalidOperationException("EM.RECOVERY.COVERAGE_LIMIT");
        if ((_quarantines.Count != 0 || _historicalCash.Count != 0 || _positionRecoveries.Count != 0) &&
            (expirySettlement is null || expirySettlement.RepairHash != RepairHash(_committed)))
            throw new NotSupportedException("EM.RECOVERY.HISTORICAL_REPAIR_REQUIRES_EXTERNAL_RECONCILIATION");
        if (_journal.Count != _sequence || _journal.Where((entry, index) => entry.Sequence != index + 1L).Any())
            throw new InvalidDataException("EM.RECOVERY.HISTORY_COVERAGE_GAP");
    }

    /// <summary>Off-path rollback after host exclusion. An unresolved/working order or position prevents release.</summary>
    public void ReleaseSubmissionOwnership(long ownerEpoch)
    {
        lock (_sync)
        {
            Transact(() =>
            {
                if (ownerEpoch <= 0 || ownerEpoch != submissionOwnerEpoch)
                    throw new InvalidOperationException("EM.SUBMISSION.RELEASE_OWNER_MISMATCH");
                if (releasedSubmissionEpoch == ownerEpoch) return false;
                if (pendingReplayOperations.Count != 0 || _orders.Values.Any(order => !order.Filled && !order.Cancelled) ||
                    _positions.Values.Any(position => position.SignedQuantity != 0))
                    throw new InvalidOperationException("EM.SUBMISSION.RELEASE_EXPOSURE_REMAINS");
                releasedSubmissionEpoch = ownerEpoch;
                Append("SubmissionOwnershipReleased", AccountAlias, Guid.Empty);
                Persist();
                return true;
            });
        }
    }
}
