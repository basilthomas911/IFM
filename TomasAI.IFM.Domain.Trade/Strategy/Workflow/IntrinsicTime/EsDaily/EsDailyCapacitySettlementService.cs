using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>Releases the shared opportunity only from committed NoTrade or fully closed, financially posted exposure.</summary>
public sealed class EsDailyCapacitySettlementService(IEventSourceActorDbContext source, IDbContextFactory databases,
    EsDailySourceReadStore sessions, IActorService actors, IPortfolioFinancialApi financial, ITradeBroker broker)
{
    public static bool DefinitiveNoTrade(IntrinsicTimeStrategyWorkflowView view) => !view.AnalysisOnly && view.DailyFuturesEntry?.EsDaily is not null
        && (view.Status == WorkflowStrategyMachineStatus.Completed && view.Outcome == StrategyWorkflowOutcome.NoTrade
            || BeforeFinancialAdmission(view))
        && view.FinancialHandoff is null && view.EntryCommit is null
        && (view.PortfolioRiskDecision?.TradeOrders.Length ?? 0) == 0;

    static bool BeforeFinancialAdmission(IntrinsicTimeStrategyWorkflowView view) =>
        (view.Status == WorkflowStrategyMachineStatus.Failed && view.Outcome is StrategyWorkflowOutcome.PipelineFailed or StrategyWorkflowOutcome.InvalidResult
            || view.Status == WorkflowStrategyMachineStatus.TimedOut && view.Outcome == StrategyWorkflowOutcome.TimedOut
            || view.Status == WorkflowStrategyMachineStatus.Cancelled && view.Outcome == StrategyWorkflowOutcome.Cancelled)
        // No Risk invocation may have been dispatched. A terminal UI state does
        // not release an in-flight or uncertain financial operation.
        && view.RiskManagement.InputWorkflowRevision == 0 && view.RiskManagement.StartedAtUtc is null
        && view.RiskManagement.Result is null && view.RiskExecution is null;

    public async Task<bool> VerifyAsync(SettleEsDailyCapacityCommand command, CancellationToken token)
    {
        var receipt = command.Settlement;
        if (receipt is null || receipt.SourceEventLogId <= 0 || receipt.SourceStreamVersion <= 0) return false;
        var session = await sessions.SessionAsync(command.EntityId, token).ConfigureAwait(false);
        if (session is null || !session.Decisions.Any(value => value.Id == receipt.DecisionId && value.Accepted)) return false;
        if (session.Settlements.Contains(receipt)) return true;
        var row = await source.GetEventLogByEventIdAsync(receipt.SourceEventLogId, token).ConfigureAwait(false);
        if (row is null || row.StreamVersion != receipt.SourceStreamVersion) return false;
        if (row.ToDomainEvent() is WorkflowStrategyStateUpdatedEvent workflow)
        {
            var evidence = workflow.State.DailyFuturesEntry?.EsDaily;
            var owner = new ActorSubject(ActorType.Command, "IntrinsicTimeStrategyWorkflowCommand", "Execute", workflow.EntityId.Format()).StreamId;
            return workflow.Id == receipt.SourceEventId && DefinitiveNoTrade(workflow.State)
                && evidence?.SessionId == command.EntityId && evidence.Decision.Id == receipt.DecisionId
                && (await source.GetEventStreamIdFromDbAsync(owner).ConfigureAwait(false))?.EventStreamId == row.EventStreamId;
        }
        if (row.ToDomainEvent() is not OrderExecutionChangedEvent changed || changed.Id != receipt.SourceEventId || changed.VerifiedPriceCorrectionId != Guid.Empty)
            return false;
        var stream = new ActorSubject(ActorType.Command, OrderExecutionActorNames.Command, "Close", changed.EntityId.Format()).StreamId;
        if ((await source.GetEventStreamIdFromDbAsync(stream).ConfigureAwait(false))?.EventStreamId != row.EventStreamId) return false;
        var execution = changed.OrderExecutionDefinition;
        if (ZeroFillCancelled(execution))
        {
            var cancelledEntry = OpeningEvidence(execution);
            if (cancelledEntry?.SessionId != command.EntityId || cancelledEntry.Decision.Id != receipt.DecisionId) return false;
            var release = await financial.GetPostingReceiptAsync(new() { PortfolioId = execution.TradeOrderId.PortfolioId, FundId = execution.TradeOrderId.FundId,
                Access = new("EsDailyCapacitySettlement", ["LedgerRead"], [execution.TradeOrderId.PortfolioId]) },
                new(BrokerExecutionAccountingIdentity.AutomaticOpeningPosting(execution.Id, FinancialCanonicalHash.Compute(execution))), token).ConfigureAwait(false);
            var outcome = release.Value?.Value?.Batch?.ProjectionFacts?.ExecutionCapacity?.Outcome;
            return release.Success && release.Value?.Status == FinancialReadStatus.Found
                && outcome is { FilledUnits: 0, CancelledUnits: > 0 } && outcome.CancelledUnits == outcome.ApprovedUnits;
        }
        if (execution.PositionType != TradeOrderPositionType.Closing || execution.Status != OrderExecutionStatus.Filled) return false;
        var close = changed.ClosedPositions.SingleOrDefault(value => value.StrategyKind == TradeStrategyKind.FuturesOutright);
        if (close is null) return false;
        var trade = await databases.TradeDb.GetEstablishedTradeAsync(close.PositionId.Trade, token).ConfigureAwait(false);
        var position = await databases.TradeDb.GetStrategyPositionAsync(close.PositionId, token).ConfigureAwait(false);
        if (trade?.DailyFuturesEntry?.EsDaily is not { } entry || entry.SessionId != command.EntityId || entry.Decision.Id != receipt.DecisionId
            || trade.Status != EstablishedTradeStatus.Closed || position?.IsOpen != false || trade.OriginalFills.Length != 1
            || trade.ClosingFills.Sum(value => value.SignedQuantity) != -trade.OriginalFills[0].SignedQuantity)
            return false;
        var posting = await financial.GetPostingReceiptAsync(new() { PortfolioId = trade.Id.PortfolioId, FundId = trade.Id.FundId,
            Access = new("EsDailyCapacitySettlement", ["LedgerRead"], [trade.Id.PortfolioId]) },
            new(BrokerExecutionAccountingIdentity.OrdinaryPosting(execution.Id)), token).ConfigureAwait(false);
        if (!posting.Success || posting.Value?.Status != FinancialReadStatus.Found || posting.Value.Value?.Batch is null) return false;
        var released = posting.Value.Value.Batch.ProjectionFacts?.ExecutionCapacity?.Outcome;
        if (released is not { ClosedUnits: 1 } || released.OrderId != close.PositionId.Trade.OrderId
            || released.FundId != trade.Id.FundId || released.ClosingExecutionId != execution.ExecutionAttemptId
            || released.SourceCommandId != changed.CommandId) return false;
        if (broker.Environment != global::TomasAI.IFM.Application.TradeBroker.Contracts.BrokerEnvironment.Emulator || broker.AccountAlias != session.Activation.AccountAlias) return false;
        var account = await broker.GetAccountSnapshotAsync(token).ConfigureAwait(false);
        return account.Complete && !account.Positions.Any(value => value.SignedQuantity != 0 && value.ContractId.StartsWith("ES", StringComparison.Ordinal));
    }

    public async Task NoTradeAsync(WorkflowStrategyStateUpdatedEvent fact, ProjectionExecutionContext execution)
    {
        if (!DefinitiveNoTrade(fact.State)) return;
        var entry = fact.State.DailyFuturesEntry!.EsDaily!;
        var version = execution.StreamVersion;
        if (version <= 0) version = (await source.GetEventLogByEventIdAsync(execution.EventId, execution.CancellationToken).ConfigureAwait(false))?.StreamVersion ?? 0;
        await ReleaseAsync(entry.SessionId, new(entry.Decision.Id, execution.EventId, version, fact.Id), execution.CancellationToken).ConfigureAwait(false);
    }

    public async Task ClosedAsync(OrderExecutionChangedEvent fact, CancellationToken token = default)
    {
        if (ZeroFillCancelled(fact.OrderExecutionDefinition) && OpeningEvidence(fact.OrderExecutionDefinition) is { } cancelled)
        {
            var stream = new ActorSubject(ActorType.Command, OrderExecutionActorNames.Command, "Settle", fact.EntityId.Format()).StreamId;
            var rows = await source.FindAggregateEventsAsync(stream, fact.CommandId, token).ConfigureAwait(false);
            var row = rows.Single(value => value.ToDomainEvent() is OrderExecutionChangedEvent observed && observed.Id == fact.Id);
            await ReleaseAsync(cancelled.SessionId, new(cancelled.Decision.Id, row.EventVersion, row.StreamVersion, fact.Id), token).ConfigureAwait(false);
            return;
        }
        if (fact.OrderExecutionDefinition.PositionType != TradeOrderPositionType.Closing || fact.OrderExecutionDefinition.Status != OrderExecutionStatus.Filled) return;
        foreach (var close in fact.ClosedPositions.Where(value => value.StrategyKind == TradeStrategyKind.FuturesOutright))
        {
            var trade = await databases.TradeDb.GetEstablishedTradeAsync(close.PositionId.Trade, token).ConfigureAwait(false);
            if (trade?.DailyFuturesEntry?.EsDaily is not { } entry) continue;
            var stream = new ActorSubject(ActorType.Command, OrderExecutionActorNames.Command, "Close", fact.EntityId.Format()).StreamId;
            var rows = await source.FindAggregateEventsAsync(stream, fact.CommandId, token).ConfigureAwait(false);
            var row = rows.Single(value => value.ToDomainEvent() is OrderExecutionChangedEvent observed && observed.Id == fact.Id);
            await ReleaseAsync(entry.SessionId, new(entry.Decision.Id, row.EventVersion, row.StreamVersion, fact.Id), token).ConfigureAwait(false);
        }
    }
    static bool ZeroFillCancelled(OrderExecutionDefinition execution) => execution.PositionType == TradeOrderPositionType.Opening
        && execution.Order.StrategyWorkflowId is not null && execution.Fills.Length == 0
        && execution.Status is OrderExecutionStatus.Cancelled or OrderExecutionStatus.Rejected;
    static EsDailyEntryEvidence? OpeningEvidence(OrderExecutionDefinition execution)
        => execution.Order.DecisionEvidence is { IsValid: true } evidence && evidence.Source == typeof(ExecuteOrderCompositionPipelineCommand).FullName
            ? evidence.Read<ExecuteOrderCompositionPipelineCommand>().WorkflowView.DailyFuturesEntry?.EsDaily : null;
    async Task ReleaseAsync(EsDailySessionEntityId id, EsDailyCapacitySettlement settlement, CancellationToken token)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var current = await sessions.SessionAsync(id, token).ConfigureAwait(false) ?? throw new InvalidOperationException("ES_DAILY.CAPACITY_OWNER_MISSING");
            if (current.Settlements.Any(value => value.DecisionId == settlement.DecisionId)) return;
            var command = new SettleEsDailyCapacityCommand
            {
                CommandId = global::TomasAI.IFM.Domain.Trade.Model.TradeHandoffIdentity.Create("es-daily-capacity-settlement", id.Format(), settlement.SourceEventId.ToString("N"), current.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                EntityId = id, ExpectedRevision = current.Revision, Settlement = settlement,
                Subject = new(ActorType.Command, SettleEsDailyCapacityCommand.Actor, SettleEsDailyCapacityCommand.Verb, id.Format())
            };
            var result = await actors.RequestAsync<SettleEsDailyCapacityCommand, EsDailySessionEntityId>(command, token).ConfigureAwait(false);
            if (result.Success) return;
            if (result.ErrorMessage?.Contains("ES_DAILY.CAPACITY_REVISION_CONFLICT", StringComparison.Ordinal) != true)
                throw new InvalidOperationException($"ES_DAILY.CAPACITY_SETTLEMENT_PENDING: {result.ErrorMessage}");
        }
        throw new InvalidOperationException("ES_DAILY.CAPACITY_REVISION_BUSY");
    }
}
