using TomasAI.IFM.Framework.TradeBroker.Contracts;

namespace TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

public sealed partial class EmulatorLedger
{
    readonly Dictionary<Guid, EmulatorPendingBrokerOperation> pendingReplayOperations = [];
    Guid? executingReplayOperation;
    TimeSpan ReplayLatency => _scenario.ReplayBrokerResponseLatency ?? TimeSpan.Zero;
    bool ReplayExecutionConfigured => _scenario.ReplaySlippageTicks != 0 || ReplayLatency != TimeSpan.Zero;
    bool DelayReplay(Guid operationId) => ReplayLatency > TimeSpan.Zero && executingReplayOperation != operationId;

    FrameworkDispatchReceipt QueueReplay(string hash, FrameworkOrderRequest? place = null,
        FrameworkLimitUpdate? modify = null, FrameworkCancelRequest? cancel = null)
    {
        if (place is not null) place = place with { Legs = [.. place.Legs] };
        var operation = place?.OperationId ?? modify?.OperationId ?? cancel!.OperationId;
        var brokerId = place?.BrokerOrderId ?? modify?.BrokerOrderId ?? cancel!.BrokerOrderId;
        var pending = new EmulatorPendingBrokerOperation(operation, hash, _clock.UtcNow + ReplayLatency, place, modify, cancel);
        if (pendingReplayOperations.Count >= 10000) throw new InvalidOperationException("EM.REPLAY.PENDING_OPERATION_CAPACITY");
        pendingReplayOperations.Add(operation, pending);
        Append("ReplayDispatchQueued", brokerId, operation);
        var receipt = StoreAndPersist(operation, hash, Receipt(operation, brokerId,
            FrameworkDispatchOutcome.AcceptedForDispatch, "EM.REPLAY.QUEUED", "Dispatch intent retained; broker response is scheduled in logical time."));
        ((IBacktestingBrokerResponseScheduler)_clock).ScheduleBrokerResponse(operation, pending.DueAtUtc, () => ExecuteReplay(pending));
        return receipt;
    }

    OrderState? ReplayTarget(string brokerId)
    {
        if (_orders.TryGetValue(brokerId, out var order)) return order;
        var request = pendingReplayOperations.Values.FirstOrDefault(value => value.Place?.BrokerOrderId == brokerId)?.Place;
        return request is null ? null : new OrderState(request);
    }

    void ExecuteReplay(EmulatorPendingBrokerOperation scheduled)
    {
        lock (_sync)
        {
            Transact(() =>
            {
                if (!pendingReplayOperations.TryGetValue(scheduled.OperationId, out var current)) return false;
                if (current != scheduled || current.DueAtUtc > _clock.UtcNow)
                    throw new InvalidOperationException("EM.REPLAY.BROKER_RESPONSE_NOT_DUE");
                pendingReplayOperations.Remove(current.OperationId);
                executingReplayOperation = current.OperationId;
                try
                {
                    var brokerId = current.Place?.BrokerOrderId ?? current.Modify?.BrokerOrderId ?? current.Cancel!.BrokerOrderId;
                    var receipt = current.Place is { } place ? Place(place)
                        : current.Modify is { } modify ? Modify(modify) : Cancel(current.Cancel!);
                    if (receipt.Outcome == FrameworkDispatchOutcome.RejectedLocally)
                    {
                        Append("ReplayBrokerRejected", brokerId, current.OperationId);
                        CommitAndPublish(new FrameworkBrokerObservation { Kind = FrameworkObservationKind.Rejected,
                            ObservationId = ObservationId("replay-reject", brokerId, _sequence), AccountAlias = AccountAlias,
                            BrokerOrderId = brokerId, OperationId = current.OperationId,
                            ComponentId = current.Place?.ComponentId ?? _orders.GetValueOrDefault(brokerId)?.Request.ComponentId ?? Guid.Empty,
                            OrderRevision = _orders.GetValueOrDefault(brokerId)?.Revision ?? 1, SourceEpoch = _generation,
                            SourceSequence = _sequence, OccurredAtUtc = _clock.UtcNow, Category = receipt.Category,
                            Detail = receipt.Detail, ExecutionFinal = current.Place is not null });
                    }
                    else if (current.Cancel is null && _orders.TryGetValue(brokerId, out var order)
                        && !order.Cancelled && !order.Filled)
                    {
                        var quotes = order.Request.Legs.Select(leg => _latestQuotes.GetValueOrDefault(leg.ContractId)).ToArray();
                        if (quotes.All(quote => quote is not null)) TryMatch(brokerId, quotes!);
                    }
                    Append("ReplayBrokerResponseCompleted", brokerId, current.OperationId);
                    Persist();
                    return true;
                }
                finally { executingReplayOperation = null; }
            });
            if (scheduled.Place is { } placed) ScheduleOrderExpiry(placed.BrokerOrderId);
        }
    }

    decimal ReplayFillPrice(FrameworkOrderLeg leg, EmulatorQuote quote, decimal tick)
    {
        if (_scenario.ReplaySlippageTicks == 0) return leg.SignedQuantity > 0 ? quote.Ask : quote.Bid;
        return leg.SignedQuantity > 0 ? quote.Ask + _scenario.ReplaySlippageTicks * tick
            : quote.Bid - _scenario.ReplaySlippageTicks * tick;
    }

    void RestoreReplayOperations(EmulatorLedgerCheckpoint checkpoint)
    {
        pendingReplayOperations.Clear();
        foreach (var pending in checkpoint.PendingReplayOperations ?? [])
        {
            var bodies = (pending.Place is null ? 0 : 1) + (pending.Modify is null ? 0 : 1) + (pending.Cancel is null ? 0 : 1);
            var hash = pending.Place is { } place ? Fingerprint(place) : pending.Modify is { } modify ? Fingerprint(modify) : Fingerprint(pending.Cancel);
            if (ReplayLatency <= TimeSpan.Zero || bodies != 1 || pending.DueAtUtc.Kind != DateTimeKind.Utc
                || pending.OperationId == Guid.Empty || pending.InputHash != hash
                || !_operations.TryGetValue(pending.OperationId, out var receipt) || receipt.Hash != hash
                || pending.DueAtUtc != receipt.Receipt.RecordedAtUtc + ReplayLatency
                || (pending.Place?.OperationId ?? pending.Modify?.OperationId ?? pending.Cancel?.OperationId) != pending.OperationId
                || (pending.Place?.AccountAlias ?? pending.Modify?.AccountAlias ?? pending.Cancel?.AccountAlias) != AccountAlias
                || !pendingReplayOperations.TryAdd(pending.OperationId, pending))
                throw new InvalidDataException("Invalid retained replay broker operation.");
        }
    }
}
