using TomasAI.IFM.Framework.TradeBroker.Contracts;

namespace TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

public sealed record EmulatorScenarioQuarantineReceipt(Guid OperationId, string EvidenceHash,
    string[] BrokerOrderIds, decimal CashReversal, DateTime QuarantinedAtUtc);

public sealed partial class EmulatorLedger
{
    readonly Dictionary<Guid, EmulatorScenarioQuarantineReceipt> _quarantines = [];
    static EmulatorScenarioQuarantineReceipt CopyQuarantine(EmulatorScenarioQuarantineReceipt receipt) => receipt with { BrokerOrderIds = [.. receipt.BrokerOrderIds] };

    /// <summary>Neutralizes a complete closed test scenario without changing its historical orders or fills.</summary>
    public EmulatorScenarioQuarantineReceipt QuarantineClosedScenarios(Guid operationId, string evidenceHash, string[] brokerOrderIds)
    {
        ArgumentNullException.ThrowIfNull(brokerOrderIds);
        lock (_sync)
        {
            return Transact(() =>
            {
                var ids = brokerOrderIds.Order(StringComparer.Ordinal).ToArray();
                if (operationId == Guid.Empty || evidenceHash.Length != 64 || ids.Length == 0 || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
                    throw new ArgumentException("An identified quarantine and unique complete order set are required.");
                if (_quarantines.TryGetValue(operationId, out var prior))
                    return prior.EvidenceHash == evidenceHash && prior.BrokerOrderIds.SequenceEqual(ids, StringComparer.Ordinal)
                        ? CopyQuarantine(prior) : throw new InvalidDataException("Quarantine identity/content conflict.");
                if (_quarantines.Values.Any(q => q.BrokerOrderIds.Intersect(ids, StringComparer.Ordinal).Any()))
                    throw new InvalidDataException("An order was already quarantined.");
                decimal reversal = 0;
                var quantities = new Dictionary<string, decimal>(StringComparer.Ordinal);
                foreach (var id in ids)
                {
                    if (!_orders.TryGetValue(id, out var order) || !order.Filled)
                        throw new InvalidDataException("Quarantine requires every order to be completely filled and final.");
                    var facts = _observations.Where(x => x.BrokerOrderId == id).ToArray();
                    foreach (var leg in order.Request.Legs)
                    {
                        var fills = facts.Where(x => x.Kind == FrameworkObservationKind.Execution && x.LegId == leg.LegId).ToArray();
                        if (fills.Length == 0 || fills.Sum(x => x.SignedQuantity) != leg.SignedQuantity)
                            throw new InvalidDataException("Quarantine requires complete original execution evidence.");
                        quantities[leg.ContractId] = quantities.GetValueOrDefault(leg.ContractId) + fills.Sum(x => x.SignedQuantity);
                        reversal += fills.Sum(x => x.SignedQuantity * x.Price * leg.CashMultiplier);
                    }
                    var commissions = facts.Where(x => x.Kind == FrameworkObservationKind.Commission).ToArray();
                    if (commissions.Length == 0) throw new InvalidDataException("Quarantine requires original commissions.");
                    reversal += commissions.Sum(x => x.Commission);
                }
                if (quantities.Values.Any(x => x != 0))
                    throw new InvalidDataException("Quarantine cannot reopen or remove an unbalanced position.");
                _cash += reversal;
                var receipt = new EmulatorScenarioQuarantineReceipt(operationId, evidenceHash, ids, reversal, _clock.UtcNow);
                _quarantines.Add(operationId, receipt);
                Append("ScenarioQuarantine", string.Join(',', ids), operationId);
                Persist();
                return CopyQuarantine(receipt);
            });
        }
    }
}
