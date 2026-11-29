using TomasAI.IFM.Framework.TradeBroker.Contracts;

namespace TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

public enum EmulatorHistoricalCashReason { OpeningCarryForward = 1, OpeningMultiplierCorrection = 2 }

/// <summary>A cash movement already committed in the financial ledger, not a new broker execution.</summary>
public sealed record EmulatorHistoricalCashEvidence(long JournalId, string JournalHash, string BrokerOrderId,
    string SourceReference, decimal CashMovement, DateTime OccurredAtUtc, EmulatorHistoricalCashReason Reason,
    decimal VerifiedMultiplier = 0);

public sealed record EmulatorHistoricalCashReceipt(Guid OperationId, string InputHash, string OriginalLedgerHash,
    EmulatorHistoricalCashEvidence[] Evidence, decimal CashBefore, decimal CashAdjustment, decimal CashAfter, DateTime AppliedAtUtc);

public sealed partial class EmulatorLedger
{
    readonly Dictionary<Guid, EmulatorHistoricalCashReceipt> _historicalCash = [];
    static EmulatorHistoricalCashReceipt CopyHistoricalCash(EmulatorHistoricalCashReceipt receipt) =>
        receipt with { Evidence = [.. receipt.Evidence] };

    /// <summary>Appends a linked cash correction without rewriting orders, fills, positions or publishing executions.</summary>
    public EmulatorHistoricalCashReceipt ReconcileHistoricalCash(Guid operationId, string expectedLedgerHash,
        IReadOnlyList<EmulatorHistoricalCashEvidence> evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        lock (_sync)
        {
            return Transact(() =>
            {
                var items = evidence.OrderBy(x => x.JournalId).ToArray();
                static bool Hash(string value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
                if (operationId == Guid.Empty || !Hash(expectedLedgerHash) || items.Length is < 1 or > 100 ||
                    items.Select(x => x.JournalId).Distinct().Count() != items.Length ||
                    items.Select(x => (x.BrokerOrderId,x.SourceReference)).Distinct().Count() != items.Length ||
                    items.Any(x => x.JournalId <= 0 || !Hash(x.JournalHash) || string.IsNullOrWhiteSpace(x.BrokerOrderId) ||
                        string.IsNullOrWhiteSpace(x.SourceReference) || x.OccurredAtUtc.Kind != DateTimeKind.Utc ||
                        x.CashMovement == 0 || decimal.Round(x.CashMovement, 2) != x.CashMovement || !Enum.IsDefined(x.Reason)))
                    throw new ArgumentException("Identified financial journals with exact currency-cent cash movements are required.");
                var inputHash = Fingerprint(new { expectedLedgerHash, Items = items });
                if (_historicalCash.TryGetValue(operationId, out var prior))
                    return prior.InputHash == inputHash ? CopyHistoricalCash(prior) :
                        throw new InvalidDataException("Historical cash operation conflicts with its committed evidence.");
                if (LedgerHash != expectedLedgerHash || _historicalCash.Values.Any(r =>
                    r.Evidence.Any(x => items.Any(item => item.JournalId == x.JournalId ||
                        item.BrokerOrderId == x.BrokerOrderId && item.SourceReference == x.SourceReference))))
                    throw new InvalidDataException("Historical cash evidence was already applied or the emulator checkpoint changed.");
                foreach (var group in items.GroupBy(x => (x.BrokerOrderId, x.Reason)))
                {
                    if (group.Key.Reason == EmulatorHistoricalCashReason.OpeningCarryForward)
                    {
                        if (_orders.Keys.Any(id => id == group.Key.BrokerOrderId || id.StartsWith(group.Key.BrokerOrderId + ".", StringComparison.Ordinal)) ||
                            _journal.Count == 0 || group.Any(x => x.OccurredAtUtc >= _journal[0].AtUtc || x.VerifiedMultiplier != 0))
                            throw new InvalidDataException("Carry-forward cash must predate this checkpoint and belong to an absent order.");
                        continue;
                    }
                    if (!_orders.TryGetValue(group.Key.BrokerOrderId, out var order) || !order.Filled || order.Request.IsClosing ||
                        _quarantines.Values.Any(q => q.BrokerOrderIds.Contains(group.Key.BrokerOrderId, StringComparer.Ordinal)) ||
                        group.Count() != order.Request.Legs.Length)
                        throw new InvalidDataException("Multiplier correction requires the complete existing, non-quarantined opening order.");
                    foreach (var leg in order.Request.Legs)
                    {
                        var fills = _observations.Where(x => x.BrokerOrderId == group.Key.BrokerOrderId &&
                            x.Kind == FrameworkObservationKind.Execution && x.LegId == leg.LegId).ToArray();
                        if (fills.Length != 1 || fills[0].SignedQuantity != leg.SignedQuantity)
                            throw new InvalidDataException("Complete original opening executions are required.");
                        var fill = fills[0];
                        var matching = group.Where(x => x.SourceReference.EndsWith(":" + fill.ExternalExecutionId, StringComparison.Ordinal)).ToArray();
                        if (matching.Length != 1 || matching[0].VerifiedMultiplier <= 0 ||
                            matching[0].OccurredAtUtc != fill.OccurredAtUtc ||
                            matching[0].CashMovement != -fill.SignedQuantity * fill.Price * (matching[0].VerifiedMultiplier - leg.CashMultiplier))
                            throw new InvalidDataException("Multiplier cash movement must match the original execution and verified multiplier exactly.");
                    }
                }
                var before = _cash;
                var delta = items.Sum(x => x.CashMovement);
                _cash += delta;
                var receipt = new EmulatorHistoricalCashReceipt(operationId, inputHash, expectedLedgerHash, items, before, delta, _cash, _clock.UtcNow);
                _historicalCash.Add(operationId, receipt);
                Append("HistoricalCashReconciliation", string.Join(',', items.Select(x => x.JournalId)), operationId);
                Persist();
                return CopyHistoricalCash(receipt);
            });
        }
    }
}
