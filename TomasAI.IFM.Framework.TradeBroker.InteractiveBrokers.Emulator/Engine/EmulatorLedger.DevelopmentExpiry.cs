namespace TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

public sealed record EmulatorExpiryReceipt(Guid OperationId, string OriginalHash, string RepairHash,
    string EvidenceHash, string FinancialReceiptHash, decimal CashBefore, decimal Movement, long Sequence,
    string InputHash);

/// <summary>Offline settlement of the reconciled November 2026 paper account. Never synthesizes executions.</summary>
public sealed partial class EmulatorLedger
{
    EmulatorExpiryReceipt? expirySettlement;
    static string RepairHash(EmulatorLedgerCheckpoint head)
        => Fingerprint(new { head.AccountAlias, head.IsolationScope, head.Quarantines,
            head.HistoricalCashReconciliations, head.PositionRecoveries });

    static EmulatorExpiryReceipt? ValidateExpiryReceipt(EmulatorLedgerCheckpoint head)
    {
        if (head.ExpirySettlement is not { } receipt) return null;
        if (head.IsolationScope != "development-trading" || head.AccountAlias != "IFM-EMULATOR-PAPER" ||
            receipt.OperationId == Guid.Empty || receipt.InputHash != Fingerprint(receipt with { InputHash = "" }) ||
            receipt.RepairHash != RepairHash(head) || receipt.FinancialReceiptHash.Length != 64 ||
            receipt.EvidenceHash.Length != 64 || receipt.OriginalHash.Length != 64 ||
            receipt.CashBefore != 1004677.20m || receipt.Movement != -8750m || receipt.Sequence != 231 ||
            head.Journal.Length < receipt.Sequence ||
            head.Journal[229].CashAfter != receipt.CashBefore ||
            head.Journal[230] is not { Kind: "VerifiedOptionExpiry", Sequence: 231 } row ||
            row.OperationId != receipt.OperationId || row.BrokerOrderId != receipt.InputHash ||
            row.CashAfter != receipt.CashBefore + receipt.Movement)
            throw new InvalidDataException("Invalid historical expiry receipt.");
        return receipt;
    }

    public EmulatorExpiryReceipt SettleDevelopmentExpiry(Guid operation, string originalHash, string evidenceHash,
        string financialReceiptHash, IReadOnlyDictionary<string,int> quantities, decimal movement)
    {
        lock (_sync)
        {
            RequireCommitted();
            if (expirySettlement is { } prior)
                return prior.OperationId == operation && prior.OriginalHash == originalHash &&
                    prior.EvidenceHash == evidenceHash && prior.FinancialReceiptHash == financialReceiptHash &&
                    prior.Movement == movement ? prior : throw new InvalidDataException("Expiry settlement conflict.");
            if (operation == Guid.Empty || originalHash != LedgerHash || evidenceHash.Length != 64 ||
                financialReceiptHash.Length != 64 || AccountAlias != "IFM-EMULATOR-PAPER" ||
                _scenario.IsolationScope != "development-trading" || _sequence != 230 || _cash != 1004677.20m ||
                movement != -8750m || _quarantines.Count != 1 || _historicalCash.Count != 1 ||
                _positionRecoveries.Count != 1 || submissionOwnerEpoch != 0 || pendingReplayOperations.Count != 0 ||
                _orders.Values.Any(x => !x.Filled && !x.Cancelled) || quantities.Count != 15 ||
                _positions.Count != quantities.Count || _positions.Any(pair =>
                    !pair.Key.StartsWith("ES20261120", StringComparison.Ordinal) ||
                    !quantities.TryGetValue(pair.Key, out var signed) || pair.Value.SignedQuantity != signed))
                throw new InvalidDataException("Expiry settlement requires the exact verified historical paper account.");
            return Transact(() =>
            {
                var receipt = new EmulatorExpiryReceipt(operation, originalHash, RepairHash(_committed), evidenceHash,
                    financialReceiptHash, _cash, movement, _sequence + 1, "");
                expirySettlement = receipt with { InputHash = Fingerprint(receipt) };
                _positions.Clear();
                _cash += movement;
                Append("VerifiedOptionExpiry", expirySettlement.InputHash, operation);
                Persist();
                return expirySettlement;
            });
        }
    }
}
