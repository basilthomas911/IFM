using TomasAI.IFM.Domain.Portfolio.CapacityReservation.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;

public static class EsDailyExecutionModel
{
    public static EsDailyExecutionChange ComputePrepareGrant(EsDailyTradeExecutionCommandState state,
        PrepareEsDailyExecutionGrantCommand command, DateTime now)
    {
        var next = command.Grant;
        if (next is null || next.GrantId == Guid.Empty || next.CommittedEventId <= 0 || next.GrantRevision <= 0 ||
            next.PortfolioId <= 0 || next.FundId <= 0 || next.AuthorityEpoch <= 0 || next.PolicyHash.Length != 64 ||
            string.IsNullOrWhiteSpace(next.AccountAlias) || !next.ExactContract.StartsWith("ES", StringComparison.Ordinal) ||
            !EsDailyQuantityModel.ValidGrant(next) || next.MaximumConsumedIntents <= 0 ||
            next.AvailableCash < 0 || next.InitialAccountCash <= 0 || next.AvailableCash > next.InitialAccountCash ||
            next.OwnerGeneration != command.OwnerGeneration || next.OwnerGeneration == Guid.Empty ||
            next.Lane != command.EntityId.Format() || next.ValidUntilUtc <= now || next.ValidUntilUtc.Kind != DateTimeKind.Utc ||
            state.Holds.Count != 0 || state.Exposure is { SignedPosition: not 0 }) return Reject("GrantPreparationInvalid");
        if (state.Grant is { } previous && !CanReplaceGrant(previous, next, command.Retirement, state.BrokerOwnerEpoch))
            return Reject("CommittedRetirementRequired");
        return new(true, "GrantPreparedAwaitingRecovery", EsDailyExecutionTransition.GrantPrepared,
            Grant: next, BrokerOwnerEpoch: state.BrokerOwnerEpoch, Retirement: command.Retirement);
    }

    public static bool CanReplaceGrant(EsDailyExecutionGrant previous, EsDailyExecutionGrant next,
        EsDailyStandingGrantRetiredEvent? retired, long epoch)
        => previous.GrantId != next.GrantId && previous.OwnerGeneration != next.OwnerGeneration &&
            previous.PortfolioId == next.PortfolioId && previous.Lane == next.Lane && retired is not null &&
            retired.EventId > 0 && retired.Id != Guid.Empty && retired.RetirementIntentId != Guid.Empty &&
            retired.Grant.GrantId == previous.GrantId && retired.Grant.OwnerGeneration == previous.OwnerGeneration &&
            FinancialCanonicalHash.Compute(retired.Grant) == FinancialCanonicalHash.Compute(previous) &&
            retired.PortfolioId == previous.PortfolioId && retired.FinancialRevision > previous.GrantRevision &&
            retired.FinancialRevision < next.GrantRevision && retired.EventId < next.CommittedEventId &&
            retired.BrokerOwnerEpoch >= epoch && retired.BrokerCommitRevision > 0;
    public static EsDailyExecutionChange ComputeRecovery(EsDailyTradeExecutionCommandState state,
        AdoptEsDailySubmissionRecoveryCommand command, DateTime now, TimeSpan maximumEvidenceAge)
    {
        var evidence = command.Evidence;
        if (evidence is null || command.OwnerGeneration == Guid.Empty || !evidence.CompleteHistoryAndOldOwnerExcluded || evidence.RecoveryOperationId == Guid.Empty ||
            evidence.BrokerOwnerEpoch <= state.BrokerOwnerEpoch || evidence.BrokerCommitRevision <= 0 ||
            evidence.CapturedAtUtc.Kind != DateTimeKind.Utc || evidence.CapturedAtUtc > now || now - evidence.CapturedAtUtc > maximumEvidenceAge ||
            evidence.Grant.GrantId == Guid.Empty || evidence.Grant.CommittedEventId <= 0 || evidence.Grant.OwnerGeneration != command.OwnerGeneration ||
            evidence.Grant.Lane != command.EntityId.Format() || evidence.Grant.PortfolioId <= 0 || evidence.Grant.FundId <= 0 ||
            state.Grant is not null && (state.OwnerGeneration != command.OwnerGeneration ||
                FinancialCanonicalHash.Compute(state.Grant) != FinancialCanonicalHash.Compute(evidence.Grant)) ||
            !evidence.Exposure.CoverageComplete || evidence.Exposure.BrokerOwnerEpoch != evidence.BrokerOwnerEpoch ||
            evidence.Exposure.ObservedAtUtc != evidence.CapturedAtUtc || evidence.Exposure.SnapshotRevision != evidence.BrokerCommitRevision ||
            evidence.Exposure.SignedPosition != 0 && !EsDailyQuantityModel.ValidQuantity(evidence.Grant, evidence.Exposure.SignedPosition) || evidence.Exposure.ConfirmedCash < 0 ||
            evidence.Exposure.SignedPosition != 0 && (evidence.Exposure.TradeId <= 0 || evidence.Exposure.PositionGeneration == Guid.Empty ||
                evidence.Exposure.Contract != evidence.Grant.ExactContract) || evidence.Intents.Length > evidence.Grant.MaximumConsumedIntents ||
            evidence.Intents.Select(x => x.IntentId).Distinct().Count() != evidence.Intents.Length ||
            evidence.Intents.Select(x => x.ConsumptionKey).Distinct(StringComparer.Ordinal).Count() != evidence.Intents.Length ||
            evidence.Intents.Count(x => x.PendingHold is not null) > 1 ||
            !evidence.Exposure.CoveredSubmissionIds.Order().SequenceEqual(evidence.Intents.Where(x => x.PendingHold is null).Select(x => x.IntentId).Order()))
            return Reject("RecoveryCoverageInvalid");
        foreach (var item in evidence.Intents)
        {
            if (item.IntentId == Guid.Empty || string.IsNullOrWhiteSpace(item.ConsumptionKey) || item.ConsumptionKey.Length > 512 ||
                item.PayloadHash.Length != 64 || !Enum.IsDefined(item.Origin) ||
                item.HasOriginalPayloadHash && state.Consumed.TryGetValue(item.ConsumptionKey, out var hash) && hash != item.PayloadHash ||
                item.PendingHold is { } hold && (hold.IntentId != item.IntentId || hold.ConsumptionKey != item.ConsumptionKey ||
                    hold.PayloadHash != item.PayloadHash || !EsDailyQuantityModel.ValidQuantity(evidence.Grant, hold.SignedQuantity) || hold.OrderId <= 0 || hold.TradeId <= 0 ||
                    hold.DecisionId == Guid.Empty || hold.Disposition != EsDailySubmissionDisposition.Accepted || !item.HasOriginalPayloadHash) ||
                item.Origin == EsDailyRecoveredIntentOrigin.AbsentUnderCompleteFence && !state.Holds.ContainsKey(item.IntentId))
                return Reject("RecoveryIdentityConflict");
        }
        if (state.Holds.Keys.Any(id => !evidence.Intents.Any(x => x.IntentId == id)) ||
            state.Consumed.Keys.Union(evidence.Intents.Select(x => x.ConsumptionKey), StringComparer.Ordinal).Count() > evidence.Grant.MaximumConsumedIntents)
            return Reject("RecoveryLocalHoldNotCovered");
        return new(true, "BrokerRecoveryWithoutEffectReplay", EsDailyExecutionTransition.RecoveryAdopted, Recovery: evidence);
    }

    public static EsDailyExecutionChange ComputeArm(EsDailyTradeExecutionCommandState state,
        ArmEsDailyExecutionCommand command, DateTime now)
    {
        var grant = command.Grant;
        if (state.Grant is not null && grant is not null && FinancialCanonicalHash.Compute(state.Grant) != FinancialCanonicalHash.Compute(grant))
            return Reject("GrantReplacementRequiresPreparation");
        if (state.Grant is not null && (state.BrokerOwnerEpoch != command.BrokerOwnerEpoch ||
            state.Exposure is not { CoverageComplete: true } current || current.BrokerOwnerEpoch != command.BrokerOwnerEpoch))
            return Reject("GrantRecoveryRequired");
        if (grant is null || grant.GrantId == Guid.Empty || grant.PortfolioId <= 0 || grant.FundId <= 0 || grant.BookId <= 0 ||
            grant.OwnerGeneration != command.OwnerGeneration || grant.CommittedEventId <= 0 || grant.GrantRevision <= 0 ||
            grant.AuthorityEpoch <= 0 || grant.PolicyHash.Length != 64 || grant.ValidUntilUtc.Kind != DateTimeKind.Utc ||
            grant.ValidUntilUtc <= now || grant.MaximumConsumedIntents <= 0 ||
            string.IsNullOrWhiteSpace(grant.AccountAlias) || !grant.ExactContract.StartsWith("ES", StringComparison.Ordinal) ||
            !grant.Lane.StartsWith("Emulator/", StringComparison.Ordinal) ||
            !grant.Lane.EndsWith("/ES/Daily", StringComparison.Ordinal) ||
            grant.Lane != command.EntityId.Format() || command.BrokerOwnerEpoch <= 0 || command.RecoveryCommitRevision <= 0 ||
            command.BrokerOwnerEpoch < state.BrokerOwnerEpoch || state.Holds.Count != 0 || grant.AvailableCash < 0 || grant.InitialAccountCash <= 0 ||
            grant.AvailableCash > grant.InitialAccountCash || !EsDailyQuantityModel.ValidGrant(grant))
            return Reject("GrantOrRecoveryNotReady");
        if (state.Exposure is { SignedPosition: not 0 } && state.Grant?.GrantId != grant.GrantId)
            return Reject("ExistingPositionGrantCannotBeReplaced");
        return new(true, "Armed", EsDailyExecutionTransition.Armed, Grant: grant,
            BrokerOwnerEpoch: command.BrokerOwnerEpoch);
    }

    public static EsDailyExecutionChange ComputeSubmission(EsDailyTradeExecutionCommandState state,
        EsDailyExecutionProposal? proposal, Guid generation, bool closing, int orderId, int tradeId,
        DateTime now, TimeSpan maximumEvidenceAge)
        => BindPreparedSubmission(state, proposal, generation, closing, orderId, tradeId,
            ComputeAdmission(state, proposal, generation, closing, now, maximumEvidenceAge));

    /// <summary>Risk is computed before consuming identifiers; no unallocated identifier enters source history.</summary>
    public static EsDailyExecutionChange ComputeAdmission(EsDailyTradeExecutionCommandState state,
        EsDailyExecutionProposal? proposal, Guid generation, bool closing, DateTime now, TimeSpan maximumEvidenceAge)
    {
        if (!closing && !state.Armed || state.Grant is not { } grant || state.OwnerGeneration != generation ||
            !closing && grant.ValidUntilUtc <= now)
            return Reject("NotReady");
        if (proposal is null || proposal.IntentId == Guid.Empty || proposal.DecisionId == Guid.Empty ||
            string.IsNullOrWhiteSpace(proposal.ConsumptionKey) || proposal.ConsumptionKey.Length > 512 ||
            !Enum.IsDefined(proposal.Strategy) || proposal.RootSymbol != "ES" || proposal.Horizon != "Daily" ||
            proposal.Contract != grant.ExactContract || !EsDailyQuantityModel.ValidQuantity(grant, proposal.SignedQuantity) ||
            proposal.LimitPrice <= 0 || proposal.LimitPrice % .25m != 0 || proposal.PolicyHash != grant.PolicyHash ||
            proposal.BrokerOwnerEpoch != state.BrokerOwnerEpoch || proposal.SnapshotRevision <= 0 ||
            proposal.EvidenceAtUtc.Kind != DateTimeKind.Utc || proposal.EvidenceAtUtc > now ||
            now - proposal.EvidenceAtUtc > maximumEvidenceAge || proposal.ValidUntilUtc.Kind != DateTimeKind.Utc ||
            proposal.ValidUntilUtc <= now || proposal.PayloadHash.Length != 64 || proposal.SourceOrdinal <= 0 ||
            proposal.ExitEvidence is{} exit && (!closing || exit.Reason is not {Length:>0 and <=128} || exit.ObservedNs<=0 ||
                exit.SourceOrdinal is <=0 || exit.SourceOrdinal>proposal.SourceOrdinal || exit.ObservedNs>checked((now.Ticks-DateTime.UnixEpoch.Ticks)*100)))
            return Reject("InvalidOrStaleEvidence");
        if (state.Consumed.ContainsKey(proposal.ConsumptionKey) || state.Holds.ContainsKey(proposal.IntentId))
            return Reject("ConsumedIntent");
        if (state.Consumed.Count >= grant.MaximumConsumedIntents - (closing ? 0 : 1)) return Reject("ConsumptionCapacityExhausted");
        if (state.Holds.Count != 0) return Reject("PendingOrUnresolvedSubmission");
        var exposure = state.Exposure;
        if (exposure is null || !exposure.CoverageComplete || exposure.BrokerOwnerEpoch != state.BrokerOwnerEpoch ||
            proposal.SnapshotRevision != exposure.SnapshotRevision || exposure.ObservedAtUtc > now ||
            now - exposure.ObservedAtUtc > maximumEvidenceAge) return Reject("ExposureNotReady");
        if (closing)
        {
            if (!EsDailyQuantityModel.Reduces(exposure.SignedPosition, proposal.SignedQuantity) || exposure.TradeId != proposal.ExistingTradeId ||
                exposure.PositionGeneration != proposal.PositionGeneration ||
                exposure.Contract != proposal.Contract) return Reject("ClosingPositionMismatch");
        }
        else
        {
            if (Math.Sign(proposal.SignedQuantity) != (proposal.Strategy == EsDailyExecutionPolicy.MorningBull ? 1 : -1))
                return Reject("StrategyDirectionMismatch");
            if (exposure.SignedPosition != 0 || proposal.ExistingTradeId != 0) return Reject("OneContractCapacityExceeded");
            var value = proposal.Requirements;
            var cashHeadroom = grant.AvailableCash + Math.Min(0, exposure.ConfirmedCash - grant.InitialAccountCash);
            if (value.GrossContracts != Math.Abs(proposal.SignedQuantity) || value.GrossContracts > grant.Envelope.GrossContracts || value.PositionSlots != 1 || value.Currency != "USD" ||
                grant.CapitalPolicy is { } capital && CapacityAdmissionModel.Funding(value) < value.GrossContracts *
                    (Math.Max(capital.AllocationPerContract, capital.InitialMarginPerContract) + EsDailyQuantityModel.Target(capital) +
                     2m * (capital.CommissionPerSide + capital.SlippagePerSide)) ||
                value.LossCharge < 0 || value.MarginRequirement < 0 ||
                value.LossCharge > grant.Envelope.LossCharge || value.MarginRequirement > grant.Envelope.MarginRequirement ||
                // The owning risk evaluator values futures at the frozen quote midpoint.
                // A passive sell limit is above that midpoint; using its limit as a
                // valuation floor incorrectly rejects valid shorts with a spread.
                value.GrossNotional <= 0 || value.GrossNotional > grant.Envelope.GrossNotional ||
                CapacityAdmissionModel.Funding(value) > CapacityAdmissionModel.Funding(grant.Envelope) ||
                CapacityAdmissionModel.Funding(value) > Math.Min(cashHeadroom, exposure.ConfirmedCash))
                return Reject("RiskEnvelopeExceeded");
            try
            {
                CapacityAdmissionModel.ValidateScopeVector(value, CapacityScopeKind.Portfolio, FinancialScopeKeys.Portfolio(grant.PortfolioId), false);
                CapacityAdmissionModel.ValidateScopeVector(value, CapacityScopeKind.Fund, FinancialScopeKeys.Fund(grant.FundId), true);
                CapacityAdmissionModel.ValidateEnvelope(value, proposal.IndependentlyDerivedRequirements,
                    Math.Min(cashHeadroom, exposure.ConfirmedCash), 0, 0, grant.Limits, []);
                foreach (var required in value.Exposures)
                {
                    var envelope = grant.Envelope.Exposures.SingleOrDefault(item => item.ScopeKind == required.ScopeKind &&
                        item.ScopeKey == required.ScopeKey && item.Measure == required.Measure && item.Unit == required.Unit);
                    if (envelope is null || Math.Abs(required.Amount) > Math.Abs(envelope.Amount)) return Reject("PublishedCapacityLimitExceeded");
                }
            }
            catch (FinancialOperationException) { return Reject("PublishedCapacityLimitExceeded"); }
        }
        return new(true, "Reserved", EsDailyExecutionTransition.Reserved,
            new(proposal.IntentId, proposal.ConsumptionKey, proposal.PayloadHash, 0, 0,
                closing, proposal.SignedQuantity, EsDailySubmissionDisposition.Unresolved, proposal.DecisionId),
            Proposal: proposal, PreparedRevision: state.Revision);
    }

    public static EsDailyExecutionChange BindPreparedSubmission(EsDailyTradeExecutionCommandState state,
        EsDailyExecutionProposal? proposal, Guid generation, bool closing, int orderId, int tradeId, EsDailyExecutionChange prepared)
    {
        if (!prepared.Accepted) return prepared;
        if (prepared.Transition != EsDailyExecutionTransition.Reserved || prepared.PreparedRevision != state.Revision ||
            !ReferenceEquals(prepared.Proposal, proposal) || generation != state.OwnerGeneration ||
            prepared.Hold is not { } hold || hold.IsClosing != closing || orderId <= 0 || tradeId <= 0 ||
            closing && tradeId != state.Exposure?.TradeId)
            return Reject("PreparedAdmissionOrIdentifiersInvalid");
        return prepared with { Hold = hold with { OrderId = orderId, TradeId = tradeId } };
    }

    public static EsDailyExecutionChange ComputeOutcome(EsDailyTradeExecutionCommandState state,
        RecordEsDailySubmissionOutcomeCommand command)
    {
        if (!state.Holds.ContainsKey(command.IntentId) || !Enum.IsDefined(command.Disposition)) return Reject("UnknownIntent");
        if (command.Disposition == EsDailySubmissionDisposition.Accepted && string.IsNullOrWhiteSpace(command.BrokerOrderId))
            return Reject("MissingBrokerAcknowledgment");
        var transition = command.Disposition switch
        {
            EsDailySubmissionDisposition.Accepted => EsDailyExecutionTransition.Accepted,
            EsDailySubmissionDisposition.Refused => EsDailyExecutionTransition.Refused,
            _ => EsDailyExecutionTransition.Unresolved
        };
        return new(true, command.Category, transition, IntentId: command.IntentId, BrokerOrderId: command.BrokerOrderId);
    }

    public static EsDailyExecutionChange ComputeAbort(EsDailyTradeExecutionCommandState state, AbortEsDailySubmissionCommand command)
        => state.Holds.ContainsKey(command.IntentId)
            ? new(true, command.Reason, EsDailyExecutionTransition.Aborted, IntentId: command.IntentId)
            : Reject("UnknownIntent");

    public static EsDailyExecutionChange ComputeExposure(EsDailyTradeExecutionCommandState state,
        AdoptEsDailyExposureEvidenceCommand command, DateTime now)
    {
        var evidence = command.Evidence;
        if (evidence is null || !evidence.CoverageComplete || evidence.BrokerOwnerEpoch != state.BrokerOwnerEpoch ||
            !EsDailyExposureAdvance.IsValid(state.Exposure, evidence) || evidence.ObservedAtUtc.Kind != DateTimeKind.Utc ||
            evidence.ObservedAtUtc > now || evidence.SignedPosition != 0 && !EsDailyQuantityModel.ValidQuantity(state.Grant, evidence.SignedPosition) || evidence.ConfirmedCash < 0 ||
            evidence.CoveredSubmissionIds.Length > 4096 || evidence.CoveredSubmissionIds.Distinct().Count() != evidence.CoveredSubmissionIds.Length ||
            evidence.CoveredSubmissionIds.Any(id => id == Guid.Empty) ||
            evidence.SignedPosition != 0 && (evidence.TradeId <= 0 || evidence.PositionGeneration == Guid.Empty || evidence.Contract != state.Grant?.ExactContract))
            return Reject("ExposureCoverageInvalid");
        foreach (var id in evidence.CoveredSubmissionIds)
        {
            if (!state.Holds.TryGetValue(id, out var hold)) continue;
            // A flat account snapshot alone cannot prove that an accepted/unknown opening is no longer working.
            // Non-fill resolution requires the complete, old-owner-fenced recovery command instead.
            if (!hold.IsClosing && (evidence.SignedPosition != hold.SignedQuantity || evidence.TradeId != hold.TradeId) ||
                hold.IsClosing && (state.Exposure is null || evidence.SignedPosition != state.Exposure.SignedPosition + hold.SignedQuantity ||
                    evidence.SignedPosition != 0 && (evidence.TradeId != hold.TradeId || evidence.PositionGeneration != state.Exposure.PositionGeneration || evidence.Contract != state.Exposure.Contract)))
                return Reject("SubmissionResolutionNotCovered");
        }
        return new(true, "ExposureAdopted", EsDailyExecutionTransition.ExposureAdopted, Exposure: evidence);
    }

    public static EsDailyExecutionChange ComputeDisarm(EsDailyTradeExecutionCommandState state, DisarmEsDailyExecutionCommand command)
        => state.Grant is null ? Reject("NotArmed") : new(true, command.Reason, EsDailyExecutionTransition.Disarmed);

    static EsDailyExecutionChange Reject(string reason) => new(false, reason, default);
}
