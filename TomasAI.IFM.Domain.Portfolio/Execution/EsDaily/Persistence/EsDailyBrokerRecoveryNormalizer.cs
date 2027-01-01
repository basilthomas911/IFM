using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;

/// <summary>Off-path translation of qualified full broker history. It performs no submission, SQL or lifecycle work.</summary>
public static class EsDailyBrokerRecoveryNormalizer
{
    public static EsDailySubmissionRecoveryEvidence Normalize(EsDailyExecutionGrant grant, BrokerSubmissionRecovery source,
        Guid recoveryOperationId, EsDailyTradeExecutionCheckpointEvent? known = null)
        => NormalizeCore(grant, source, recoveryOperationId, known, false);

    // Current-owner evidence can resolve observed fills only. Never pass it to the recovery/rearm command.
    public static EsDailyExposureEvidence CurrentExposure(EsDailyExecutionGrant grant, BrokerSubmissionRecovery source, long epoch)
    {
        Demand(source.OwnerEpoch == epoch && epoch > 0, "Current owner epoch changed.");
        return NormalizeCore(grant, source, Guid.Empty, null, true).Exposure;
    }

    static EsDailySubmissionRecoveryEvidence NormalizeCore(EsDailyExecutionGrant grant, BrokerSubmissionRecovery source,
        Guid recoveryOperationId, EsDailyTradeExecutionCheckpointEvent? known, bool current)
    {
        Demand((current || recoveryOperationId != Guid.Empty) && grant.CommittedEventId > 0 && grant.GrantId != Guid.Empty &&
            source.AccountAlias == grant.AccountAlias && source.OwnerEpoch > 0 && source.CommitRevision > 0 &&
            source.Account.Complete && source.Account.AccountAlias == grant.AccountAlias && source.Account.Currency == "USD" &&
            source.Account.Generation == source.BrokerGeneration && source.Account.AsOfUtc.Kind == DateTimeKind.Utc &&
            source.Account.SourceSequence == source.CommitRevision && source.Account.CashBalance >= 0,
            "Recovery account, source cut or ownership evidence is incomplete.");
        Demand(known is null || known.Grant?.GrantId == grant.GrantId && known.OwnerGeneration == grant.OwnerGeneration,
            "The local checkpoint belongs to another grant/generation.");
        Demand(source.Orders.Select(x => x.Request.OperationId).Distinct().Count() == source.Orders.Length &&
            source.Identities.Select(x => x.OperationId).Distinct().Count() == source.Identities.Length,
            "Recovery contains duplicate order/identity keys.");
        Demand(!source.Orders.Any(x => !x.Filled && !x.Cancelled && x.Identity?.GrantId != grant.GrantId),
            "A working order outside this grant prevents isolated lane recovery.");
        var orders = source.Orders.ToDictionary(x => x.Request.OperationId);
        var receipts = source.Receipts.GroupBy(x => x.OperationId).ToDictionary(x => x.Key, x => x.ToArray());
        var intents = new List<EsDailyRecoveredIntent>();
        var positions = new Dictionary<int, int>();
        foreach (var identity in source.Identities.Where(x => x.GrantId == grant.GrantId))
        {
            Demand(identity.PortfolioId == grant.PortfolioId && identity.FundId == grant.FundId && identity.Lane == grant.Lane &&
                identity.GrantRevision == grant.GrantRevision && (identity.OwnerEpoch < source.OwnerEpoch || current && identity.OwnerEpoch == source.OwnerEpoch) &&
                identity.OperationId != Guid.Empty && identity.DecisionId != Guid.Empty && identity.OrderId > 0 && identity.TradeId > 0 &&
                !string.IsNullOrWhiteSpace(identity.ConsumptionKey) && identity.ConsumptionKey.Length <= 512,
                "Recovered broker correlation conflicts with Portfolio/Fund grant ownership.");
            if (!orders.TryGetValue(identity.OperationId, out var order))
            {
                Demand(receipts.TryGetValue(identity.OperationId, out var outcomes) && outcomes.Length == 1 &&
                    outcomes[0].Outcome == BrokerDispatchOutcome.RejectedLocally,
                    "An identity without an order needs a definitive refusal, never an assumed failure.");
                // Preserve a tombstone, explicitly without pretending the missing original risk payload was recovered.
                intents.Add(new(identity.OperationId, identity.ConsumptionKey,
                    FinancialCanonicalHash.Compute(new { Kind = "RecoveredRefusalWithoutRiskTail", identity.OperationId }),
                    false, null, EsDailyRecoveredIntentOrigin.DefinitiveRefusal));
                continue;
            }
            var request = order.Request;
            Demand(order.Identity == identity && request.AccountAlias == grant.AccountAlias && request.Environment == BrokerEnvironment.Emulator &&
                request.ComponentId == identity.DecisionId && request.Shape == BrokerOrderShape.FuturesOutright && request.Legs.Length == 1 &&
                request.Legs[0].ContractId == grant.ExactContract && EsDailyQuantityModel.ValidQuantity(grant, request.Legs[0].SignedQuantity) &&
                request.Legs[0].CashMultiplier == 50 && request.TickIncrement == .25m && request.ContractReferenceHash == grant.PolicyHash &&
                request.ApprovalHash.Length == 64 && order.FilledUnits >= 0 && order.FilledUnits <= Math.Abs(request.Legs[0].SignedQuantity) && (!order.Filled || order.FilledUnits == Math.Abs(request.Legs[0].SignedQuantity)),
                "Recovered ES order does not match its exact authorized contract/correlation.");
            var quantity = request.Legs[0].SignedQuantity;
            positions[identity.TradeId] = positions.GetValueOrDefault(identity.TradeId) + Math.Sign(quantity) * order.FilledUnits;
            var pending = order.Filled || order.Cancelled ? null : new EsDailyExecutionHold(identity.OperationId, identity.ConsumptionKey,
                request.ApprovalHash, identity.OrderId, identity.TradeId, request.IsClosing, quantity,
                EsDailySubmissionDisposition.Accepted, identity.DecisionId);
            intents.Add(new(identity.OperationId, identity.ConsumptionKey, request.ApprovalHash, true, pending, EsDailyRecoveredIntentOrigin.BrokerOrder));
        }
        Demand(!source.Orders.Any(x => x.Identity?.GrantId == grant.GrantId && !source.Identities.Contains(x.Identity)),
            "Recovered order has no covered correlation identity.");
        foreach (var hold in known?.Holds ?? [])
        {
            if (intents.Any(x => x.IntentId == hold.IntentId)) continue;
            Demand(!orders.ContainsKey(hold.IntentId) && !source.Identities.Any(x => x.OperationId == hold.IntentId) && !receipts.ContainsKey(hold.IntentId),
                "A local hold has conflicting broker ownership evidence.");
            // Only a full covered history plus a new old-owner fence can prove that this pre-call hold had no broker effect.
            intents.Add(new(hold.IntentId, hold.ConsumptionKey, hold.PayloadHash, true, null, EsDailyRecoveredIntentOrigin.AbsentUnderCompleteFence));
        }
        var live = positions.Where(x => x.Value != 0).ToArray();
        Demand(live.Length <= 1 && live.All(x => EsDailyQuantityModel.ValidQuantity(grant, x.Value)) && intents.Count <= grant.MaximumConsumedIntents &&
            intents.Select(x => x.ConsumptionKey).Distinct(StringComparer.Ordinal).Count() == intents.Count &&
            intents.Count(x => x.PendingHold is not null) <= 1,
            "Recovered history exceeds the single-contract/intent envelope.");
        var signed = live.Length == 0 ? 0 : live[0].Value;
        Demand(source.Account.Positions.Length == (signed == 0 ? 0 : 1) &&
            (signed == 0 || source.Account.Positions[0].ContractId == grant.ExactContract && source.Account.Positions[0].SignedQuantity == signed),
            "Broker positions cannot be explained by this grant's complete correlated history.");
        var trade = live.Length == 0 ? 0 : live[0].Key;
        var generation = trade == 0 ? Guid.Empty : Guid.ParseExact(FinancialCanonicalHash.Compute(new
            { grant.OwnerGeneration, TradeId = trade, grant.GrantId })[..32], "N");
        return new()
        {
            RecoveryOperationId = recoveryOperationId, Grant = grant, BrokerOwnerEpoch = source.OwnerEpoch,
            BrokerCommitRevision = source.CommitRevision, CapturedAtUtc = source.Account.AsOfUtc,
            CompleteHistoryAndOldOwnerExcluded = !current, Intents = intents.ToArray(),
            Exposure = new() { SnapshotRevision = source.CommitRevision, BrokerOwnerEpoch = source.OwnerEpoch,
                ObservedAtUtc = source.Account.AsOfUtc, SignedPosition = signed, TradeId = trade, PositionGeneration = generation,
                ConfirmedCash = source.Account.CashBalance, Contract = signed == 0 ? string.Empty : grant.ExactContract,
                CoverageComplete = true, CoveredSubmissionIds = intents.Where(x => x.PendingHold is null).Select(x => x.IntentId).ToArray() }
        };
    }

    static void Demand(bool valid, string reason)
    {
        if (!valid) throw new InvalidDataException(reason);
    }
}
