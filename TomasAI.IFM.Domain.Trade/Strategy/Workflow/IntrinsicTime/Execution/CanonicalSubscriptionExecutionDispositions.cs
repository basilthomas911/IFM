using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution;

public sealed partial class CanonicalSubscriptionOwnershipVerifier
{
    /// <summary>Authenticates an execution event which must be acknowledged without creating a working-order lease.
    /// A filled opening retains existing working coverage until its later position event transfers ownership;
    /// a closing order uses its authenticated position's existing coverage.</summary>
    public async Task<bool> VerifyExecutionDispositionAsync(OrderExecutionChangedEvent source, long eventLogId, CancellationToken token)
    {
        var execution = source.OrderExecutionDefinition;
        var filledOpening = CanonicalSubscriptionOwnershipBridge.IsSelected(source) && execution.Fills.Length > 0 &&
            execution.Status is OrderExecutionStatus.Filled or OrderExecutionStatus.Cancelled;
        var closing = execution.PositionType == TradeOrderPositionType.Closing;
        if (!filledOpening && !closing) return false;
        // Other strategy families retain their existing subscription ownership path.
        if (closing && (execution.Components.Length != 1 || execution.Components[0].StrategyKind != TradeStrategyKind.FuturesOutright)) return false;
        if (closing && execution.TargetPositionId is { IsValid: true } candidate &&
            await db.TradeDb.GetStrategyPositionAsync(candidate, token).ConfigureAwait(false) is { DailyFuturesEntry.EsDaily: null }) return false;
        var row = await events.GetEventLogByEventIdAsync(eventLogId, token).ConfigureAwait(false);
        if (row?.ToDomainEvent() is not OrderExecutionChangedEvent committed || row.StreamVersion <= 0 ||
            source.Id == Guid.Empty || source.VerifiedPriceCorrectionId != Guid.Empty ||
            FinancialCanonicalHash.Compute(committed with { EventId = 0 }) != FinancialCanonicalHash.Compute(source with { EventId = 0 }) ||
            source.EntityId != execution.Id)
            throw new InvalidDataException("Execution subscription disposition differs from its exact committed source.");

        if (filledOpening)
        {
            var accepted = await handoffs.ReadAsync(execution.Id, token).ConfigureAwait(false)
                ?? throw new InvalidDataException("Filled subscription disposition has no accepted opening.");
            if (!MatchesBoundOrder(accepted, execution) || accepted.Order.Components.Length != 1)
                throw new InvalidDataException("Filled subscription disposition differs from the bound opening.");
            var creation = await ReadOrderCreationAsync(execution.Id, token).ConfigureAwait(false);
            var openingProof = await CreateProofAsync(creation.ToDomainEvent(), creation.EventVersion, token).ConfigureAwait(false)
                ?? throw new InvalidDataException("Filled subscription disposition has no committed opening authorization.");
            await VerifyAsync(openingProof, false, token).ConfigureAwait(false);
            if (creation.EventVersion >= eventLogId || execution.OrderQuantity != 1 || execution.CumulativeFilledQuantity != 1 ||
                execution.Fills.Length != 1 || accepted.Order.Components[0].Legs.Length != 1 ||
                execution.Fills[0].ExecutionAttemptId != execution.ExecutionAttemptId ||
                execution.Fills[0].ComponentId != accepted.Order.Components[0].ComponentId ||
                execution.Fills[0].TradeLegId != accepted.Order.Components[0].Legs[0].TradeLegId ||
                execution.Fills[0].SignedQuantity != accepted.Order.Components[0].Legs[0].SignedQuantity)
                throw new InvalidDataException("Filled subscription disposition differs from the exact one-contract opening fill.");
            // This is only a processing receipt. No intent mutation or position claim is made here:
            // the existing working lease remains until the genuine position/marker acquisition path succeeds.
            return true;
        }
        StrategyPositionId target;
        {
            if (execution.TargetPositionId is not { IsValid: true } position || execution.Order.TargetPositionId != position ||
                execution.Order.PositionType != TradeOrderPositionType.Closing || execution.Order.StrategyWorkflowId is not null)
                throw new InvalidDataException("Closing subscription disposition has no exact closing target.");
            target = position;
            var actual = await db.TradeDb.GetStrategyPositionAsync(target, token).ConfigureAwait(false)
                ?? throw new InvalidDataException("Closing subscription disposition target is unavailable.");
            if (actual.DailyFuturesEntry?.EsDaily is null) return false;
            var creation = await ReadOrderCreationAsync(execution.Id, token).ConfigureAwait(false);
            if (creation.EventVersion > eventLogId || creation.ToDomainEvent() is not OrderExecutionChangedEvent initial ||
                !MatchesClosingExecution(initial.OrderExecutionDefinition, execution, target))
                throw new InvalidDataException("Closing subscription disposition differs from its accepted execution creation.");
        }

        var positionCreation = await ReadPositionCreationAsync(target, token).ConfigureAwait(false);
        if (positionCreation.EventVersion >= eventLogId)
            throw new InvalidDataException("Closing subscription disposition predates its position.");
        var proof = await CreateProofAsync(positionCreation.ToDomainEvent(), positionCreation.EventVersion, token).ConfigureAwait(false)
            ?? throw new InvalidDataException("Execution subscription disposition target has no ES/Daily authorization.");
        var authorization = await VerifyAsync(proof, true, token).ConfigureAwait(false);
        if (closing)
        {
            var accepted = await handoffs.ReadAsync(proof.ExecutionId, token).ConfigureAwait(false)
                ?? throw new InvalidDataException("Closing subscription disposition opening is unavailable.");
            var original = accepted.Order.Components.Single();
            if (execution.Components.Length != 1 || execution.Components[0].StrategyKind != TradeStrategyKind.FuturesOutright ||
                execution.Components[0].Legs.Length != 1 || original.Legs.Length != 1 ||
                execution.Components[0].Legs[0].ContractId != original.Legs[0].ContractId ||
                execution.Components[0].Legs[0].CashMultiplier != original.Legs[0].CashMultiplier ||
                execution.Components[0].Legs[0].SignedQuantity != -original.Legs[0].SignedQuantity ||
                authorization.State.CompositionContracts!.ContractIds.Single() != execution.Components[0].Legs[0].ContractId)
                throw new InvalidDataException("Closing subscription disposition differs from the exact authorized ES position.");
        }
        return true;
    }

    internal static bool MatchesClosingExecution(OrderExecutionDefinition creation, OrderExecutionDefinition current, StrategyPositionId target)
        => creation.Status == OrderExecutionStatus.Pending && creation.PositionType == TradeOrderPositionType.Closing &&
            creation.TargetPositionId == target && current.TargetPositionId == target && current.Id == creation.Id &&
            current.PositionType == creation.PositionType && current.Channel == creation.Channel &&
            current.StartedAtUtc == creation.StartedAtUtc && current.OrderRevision == creation.OrderRevision &&
            current.Order.Status == TradeOrderStatus.Executing && current.Order.BoundExecutionAttemptId == current.ExecutionAttemptId &&
            current.Order.BoundExecutionChannel == current.Channel && current.Order.ExecutionBoundAtUtc is { Kind: DateTimeKind.Utc } &&
            FinancialCanonicalHash.Compute(current.Order) == FinancialCanonicalHash.Compute(creation.Order) &&
            FinancialCanonicalHash.Compute(current.Components) == FinancialCanonicalHash.Compute(creation.Components) &&
            FinancialCanonicalHash.Compute(current.Components) == FinancialCanonicalHash.Compute(current.Order.Components);
}
