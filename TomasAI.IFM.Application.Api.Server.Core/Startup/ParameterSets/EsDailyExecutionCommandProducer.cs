using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.OrderComposition;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Cache-only freezing boundary. It calculates no risk, allocates no business IDs and performs no repair or I/O.</summary>
public sealed partial class EsDailyExecutionCommandProducer(EsDailyExecutionHostPermit hostPermit, TimeProvider? timeProvider = null)
{
    readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    Prepared? current;

    public void Publish(EsDailyExecutionGrant grant, EsDailyExposureEvidence exposure, EsDailyExecutionHostPermit permit)
    {
        if (!ReferenceEquals(hostPermit, permit) || grant.CommittedEventId <= 0 || grant.OwnerGeneration == Guid.Empty ||
            !exposure.CoverageComplete || exposure.BrokerOwnerEpoch <= 0 || exposure.SnapshotRevision <= 0 ||
            grant.Lane != $"Emulator/{Uri.EscapeDataString(grant.AccountAlias)}/ES/Daily")
            throw new InvalidOperationException("Producer preparation requires committed exact-lane Portfolio authority and normalized coverage.");
        var detachedGrant = MessagePackSerializer.Deserialize<EsDailyExecutionGrant>(MessagePackSerializer.Serialize(grant));
        var detachedExposure = MessagePackSerializer.Deserialize<EsDailyExposureEvidence>(MessagePackSerializer.Serialize(exposure));
        Volatile.Write(ref current, new(detachedGrant, detachedExposure));
    }

    public void Invalidate(EsDailyExecutionHostPermit permit)
    {
        if (!ReferenceEquals(hostPermit, permit)) throw new InvalidOperationException("Host preparation capability required.");
        Volatile.Write(ref current, null);
    }

    public bool TryCreateOpening(ExecuteRiskManagementPipelineCommand calculation, EsDailyExecutionPolicy strategy,
        out SubmitEsDailyOpeningCommand? command, out string reason)
    {
        command = null; reason = "ProducerNotReady";
        var prepared = Volatile.Read(ref current);
        if (prepared?.Grant.CapitalPolicy is not null)
        { reason = EsDailyLegacyRouteAdmission.UnsupportedReason; return false; }
        var now = clock.GetUtcNow().UtcDateTime;
        if (prepared is null || prepared.Grant.ValidUntilUtc <= now || prepared.Exposure.SignedPosition != 0 ||
            prepared.Exposure.ObservedAtUtc > now || now - prepared.Exposure.ObservedAtUtc > TimeSpan.FromSeconds(2)) return false;
        try
        {
            if (calculation.MarketSnapshot.Instruments.Length != 1 || calculation.ExpiresAtUtc <= now ||
                calculation.EvaluatedAtUtc > now || now - calculation.EvaluatedAtUtc > TimeSpan.FromSeconds(2)) return false;
            var payload = MessagePackSerializer.Serialize(calculation);
            if (payload.Length > 1_048_576) { reason = "RiskCalculationInputTooLarge"; return false; }
            // Read only the detached copy; shared cache arrays may be replaced immediately after this boundary.
            var frozen = MessagePackSerializer.Deserialize<ExecuteRiskManagementPipelineCommand>(payload);
            var candidate = OrderCompositionContracts.ReadResult(frozen.CompositionResult).Candidate;
            var evidence = frozen.EsDailyStopEvidence;
            if (candidate is null || candidate.Legs.Length != 1 || evidence?.Decision is not { Accepted: true } decision ||
                decision.Id == Guid.Empty || evidence.SourceEpoch == Guid.Empty || candidate.PortfolioId != prepared.Grant.PortfolioId ||
                candidate.FundId != prepared.Grant.FundId || candidate.Legs[0].InstrumentId != prepared.Grant.ExactContract ||
                candidate.OrderId != 0 || candidate.PrimaryTradeId != 0) return false;
            var signalAt = DateTime.UnixEpoch.AddTicks(decision.SignalNs / 100);
            if (signalAt > now || now - signalAt > TimeSpan.FromSeconds(2) || evidence.EntryWindowEndUtc <= now || evidence.FlattenAtUtc <= now)
            { reason = "StrategyDecisionExpired"; return false; }
            var proposal = new EsDailyExecutionProposal { IntentId = Guid.NewGuid(), DecisionId = decision.Id,
                ConsumptionKey = $"{prepared.Grant.GrantId:N}/{evidence.SourceEpoch:N}/{decision.Id:N}", Strategy = strategy,
                Contract = prepared.Grant.ExactContract, RootSymbol = "ES", Horizon = "Daily", SignedQuantity = decision.TradeDirection,
                LimitPrice = candidate.Pricing.WorstDebit * decision.TradeDirection, ValidUntilUtc = frozen.ExpiresAtUtc,
                PolicyHash = prepared.Grant.PolicyHash, BrokerOwnerEpoch = prepared.Exposure.BrokerOwnerEpoch,
                SnapshotRevision = prepared.Exposure.SnapshotRevision, EvidenceAtUtc = frozen.EvaluatedAtUtc,
                SourceOrdinal = decision.SignalOrdinal, RiskCalculationInput = payload };
            proposal = proposal with { PayloadHash = EsDailyExecutionPayloadHash.Compute(proposal) };
            command = new() { CommandId = Guid.NewGuid(), EntityId = new(prepared.Grant.Lane), OwnerGeneration = prepared.Grant.OwnerGeneration,
                Subject = new(ActorType.Command, SubmitEsDailyOpeningCommand.Actor, SubmitEsDailyOpeningCommand.Verb, prepared.Grant.Lane),
                Proposal = proposal };
            MessageOrigins.DerivePublication(calculation, command, "es-daily-execution-candidate/v1", decision.Id.ToString("N"));
            reason = "FrozenCandidate"; return true;
        }
        catch (ArgumentException) { reason = "ProducerInputInvalid"; return false; }
        catch (MessagePackSerializationException) { reason = "ProducerInputInvalid"; return false; }
        catch (InvalidOperationException) { reason = "ProducerInputInvalid"; return false; }
    }

    public bool TryCreateClosing(Guid decisionId, EsDailyExecutionPolicy strategy, long sourceOrdinal, decimal price,
        out SubmitEsDailyClosingCommand? command)
        => TryCreateReduction(decisionId, strategy, sourceOrdinal, price, null, out command);

    public bool TryCreateClosing(Guid decisionId, EsDailyExecutionPolicy strategy, long sourceOrdinal, decimal price,
        EsDailyExecutionExitEvidence? exitEvidence, out SubmitEsDailyClosingCommand? command)
        => TryCreateReduction(decisionId, strategy, sourceOrdinal, price, null, exitEvidence, out command);

    public bool TryCreateReduction(Guid decisionId, EsDailyExecutionPolicy strategy, long sourceOrdinal, decimal price,
        int? contractsToClose, out SubmitEsDailyClosingCommand? command)
        => TryCreateReduction(decisionId,strategy,sourceOrdinal,price,contractsToClose,null,out command);

    public bool TryCreateReduction(Guid decisionId, EsDailyExecutionPolicy strategy, long sourceOrdinal, decimal price,
        int? contractsToClose, EsDailyExecutionExitEvidence? exitEvidence, out SubmitEsDailyClosingCommand? command)
    {
        command = null;
        var prepared = Volatile.Read(ref current);
        var now = clock.GetUtcNow().UtcDateTime;
        if (prepared is null || !Enum.IsDefined(strategy) || decisionId == Guid.Empty || sourceOrdinal <= 0 ||
            price <= 0 || price % .25m != 0 || !EsDailyQuantityModel.ValidQuantity(prepared.Grant, prepared.Exposure.SignedPosition) ||
            contractsToClose is <= 0 || contractsToClose > Math.Abs(prepared.Exposure.SignedPosition) ||
            prepared.Exposure.TradeId <= 0 || prepared.Exposure.PositionGeneration == Guid.Empty ||
            prepared.Exposure.Contract != prepared.Grant.ExactContract || prepared.Exposure.ObservedAtUtc > now ||
            now - prepared.Exposure.ObservedAtUtc > TimeSpan.FromSeconds(2)) return false;
        // An expired opening grant cannot prevent a matched, fresh position-reducing close.
        var proposal = new EsDailyExecutionProposal { IntentId = Guid.NewGuid(), DecisionId = decisionId, Strategy = strategy,
            ConsumptionKey = $"{prepared.Grant.GrantId:N}/{prepared.Exposure.PositionGeneration:N}/close/{decisionId:N}" + (contractsToClose is null ? "" : $"/reduce/{prepared.Exposure.SnapshotRevision}/{contractsToClose}"),
            Contract = prepared.Grant.ExactContract, RootSymbol = "ES", Horizon = "Daily", SignedQuantity = -Math.Sign(prepared.Exposure.SignedPosition) * (contractsToClose ?? Math.Abs(prepared.Exposure.SignedPosition)),
            LimitPrice = price, ValidUntilUtc = now.AddSeconds(2), PolicyHash = prepared.Grant.PolicyHash,
            BrokerOwnerEpoch = prepared.Exposure.BrokerOwnerEpoch, SnapshotRevision = prepared.Exposure.SnapshotRevision,
            EvidenceAtUtc = now, SourceOrdinal = sourceOrdinal, ExistingTradeId = prepared.Exposure.TradeId,
            PositionGeneration = prepared.Exposure.PositionGeneration, ExitEvidence=exitEvidence };
        proposal = proposal with { PayloadHash = EsDailyExecutionPayloadHash.Compute(proposal) };
        command = new() { CommandId = Guid.NewGuid(), EntityId = new(prepared.Grant.Lane), OwnerGeneration = prepared.Grant.OwnerGeneration,
            Subject = new(ActorType.Command, SubmitEsDailyClosingCommand.Actor, SubmitEsDailyClosingCommand.Verb, prepared.Grant.Lane), Proposal = proposal };
        return true;
    }

    sealed record Prepared(EsDailyExecutionGrant Grant, EsDailyExposureEvidence Exposure);
}
