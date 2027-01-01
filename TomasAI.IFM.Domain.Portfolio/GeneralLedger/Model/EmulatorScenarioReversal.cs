using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;

/// <summary>Reverses complete journals from a quarantined emulator scenario, preserving original accounting.</summary>
public static class EmulatorScenarioReversal
{
    public sealed record OriginalJournal(long JournalId, string JournalHash, decimal DebitTotal, LedgerPostingRequest Posting);

    public static LedgerPostingBatchRequest Create(IReadOnlyList<OriginalJournal> originals,
        LedgerPostingRule reversalRule, Guid operationId, DateTime atUtc)
    {
        ArgumentNullException.ThrowIfNull(originals);
        ArgumentNullException.ThrowIfNull(reversalRule);
        if (operationId == Guid.Empty || atUtc.Kind != DateTimeKind.Utc || originals.Count is < 1 or > 100 ||
            reversalRule.Kind != LedgerTransactionKind.Reversal || originals.Select(x => x.JournalId).Distinct().Count() != originals.Count)
            throw new ArgumentException("Identified complete journals and a reversal rule are required.");
        var first = originals[0].Posting;
        var items = originals.OrderBy(x => x.JournalId).Select(original =>
        {
            var source = original.Posting;
            if (original.JournalId <= 0 || original.JournalHash.Length != 64 || original.DebitTotal <= 0 ||
                decimal.Round(original.DebitTotal, 2) != original.DebitTotal || source.BookId != first.BookId || source.FundId != first.FundId ||
                source.Source.TradeId is not > 0 || source.TransactionKind is not
                    (LedgerTransactionKind.TradeSettlement or LedgerTransactionKind.Commission or LedgerTransactionKind.ModeledExecutionCost or LedgerTransactionKind.RealizedPnl or LedgerTransactionKind.Valuation))
                throw new ArgumentException("Only complete, identified trading journals from one Fund/book can be quarantined.");
            var hash = FinancialCanonicalHash.Compute(original);
            return new LedgerPostingRequest {
                BookId = source.BookId, FundId = source.FundId, Currency = source.Currency,
                TransactionKind = LedgerTransactionKind.Reversal, RelatedJournalId = original.JournalId,
                Amount = original.DebitTotal, AccountingDate = DateOnly.FromDateTime(atUtc), ValueDate = source.ValueDate,
                Description = $"Quarantine emulator test scenario; reverse journal {original.JournalId}",
                PostingRule = new() { RuleId = reversalRule.RuleId, Version = reversalRule.Version, ContentHash = reversalRule.ContentHash },
                Source = source.Source with { System = "IFM-EmulatorScenarioQuarantine", SourceContentHash = hash,
                    SourceEntityId = $"Quarantine:{operationId:N}:{original.JournalId}",
                    SourceEventId = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{operationId:N}|{original.JournalId}"))[..16]),
                    SourceSequence = original.JournalId, OccurredAtUtc = atUtc }
            };
        }).ToArray();
        return new() { BookId = first.BookId, Items = items, BatchSourceReference = $"EmulatorQuarantine:{operationId:N}",
            ManifestHash = FinancialCanonicalHash.Compute(items) };
    }
}
