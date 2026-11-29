using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;

/// <summary>Moves legacy realization cash effects to settlement basis without changing income, fills or original journals.</summary>
public static class LegacyRealizationCashReclassification
{
    public sealed record OriginalJournal(long JournalId, string JournalHash, LedgerPostingRequest Posting,
        decimal CashMovement, decimal AssetMovement, decimal RealizedIncome);

    public static LedgerPostingBatchRequest Create(IReadOnlyList<OriginalJournal> originals,
        LedgerPostingRule legacyRealization, LedgerPostingRule settlement, LedgerPostingRule currentRealization,
        Guid operationId, DateTime atUtc)
    {
        ArgumentNullException.ThrowIfNull(originals);
        ArgumentNullException.ThrowIfNull(legacyRealization);
        ArgumentNullException.ThrowIfNull(settlement);
        ArgumentNullException.ThrowIfNull(currentRealization);
        if (operationId == Guid.Empty || atUtc.Kind != DateTimeKind.Utc || originals.Count is < 1 or > 100 ||
            originals.Select(x => x.JournalId).Distinct().Count() != originals.Count ||
            legacyRealization.Kind != LedgerTransactionKind.RealizedPnl || currentRealization.Kind != LedgerTransactionKind.RealizedPnl ||
            settlement.Kind != LedgerTransactionKind.TradeSettlement || !settlement.RequiresConfirmedMovement ||
            legacyRealization.Debit != settlement.Credit || currentRealization.Debit != settlement.Debit ||
            legacyRealization.Credit != currentRealization.Credit || settlement.Debit == settlement.Credit)
            throw new ArgumentException("Identified legacy cash realizations and matching current asset/cash/income rules are required.");
        var first = originals[0].Posting;
        var items = originals.OrderBy(x => x.JournalId).Select(original =>
        {
            var prior = original.Posting;
            if (original.JournalId <= 0 || original.JournalHash.Length != 64 || prior.TransactionKind != LedgerTransactionKind.RealizedPnl ||
                prior.BookId <= 0 || prior.FundId <= 0 || prior.BookId != first.BookId || prior.FundId != first.FundId ||
                prior.Currency != "USD" || prior.Amount == 0 || decimal.Round(prior.Amount, 2) != prior.Amount ||
                prior.PostingRule.RuleId != legacyRealization.RuleId || prior.PostingRule.Version != legacyRealization.Version ||
                prior.PostingRule.ContentHash != legacyRealization.ContentHash || prior.Source.TradeId is not > 0 ||
                prior.Source.SourceEventId == Guid.Empty || prior.Source.SourceContentHash.Length != 64 ||
                original.CashMovement != prior.Amount || original.AssetMovement != 0 || original.RealizedIncome != prior.Amount)
                throw new ArgumentException("Original posted journal must prove the exact legacy duplicate cash effect and realized income.");
            var evidence = FinancialCanonicalHash.Compute(new { operationId, original, legacyRealization, settlement, currentRealization });
            var reference = $"LegacyRealizationCash:{operationId:N}:{original.JournalId}";
            return new LedgerPostingRequest {
                BookId = prior.BookId, FundId = prior.FundId, Currency = prior.Currency,
                TransactionKind = LedgerTransactionKind.TradeSettlement, Amount = prior.Amount,
                AccountingDate = DateOnly.FromDateTime(atUtc), ValueDate = prior.ValueDate,
                RelatedJournalId = original.JournalId,
                Description = $"Reclassify legacy realized P&L cash posting; original journal {original.JournalId} preserved",
                PostingRule = new() { RuleId = settlement.RuleId, Version = settlement.Version, ContentHash = settlement.ContentHash },
                Source = prior.Source with { System = "IFM-LegacyRealizationCashReclassification", SourceEntityId = reference,
                    SourceEventId = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(reference))[..16]),
                    SourceContentHash = evidence, SourceSequence = original.JournalId, OccurredAtUtc = atUtc, FillId = reference },
                MovementEvidence = new() { Status = MovementStatus.Confirmed, SourceReference = reference,
                    ContentHash = evidence, ObservedAtUtc = atUtc, ReceivedAtUtc = atUtc, ValidUntilUtc = atUtc.AddDays(1) }
            };
        }).ToArray();
        return new() { BookId = first.BookId, Items = items, BatchSourceReference = $"LegacyRealizationCash:{operationId:N}",
            ManifestHash = FinancialCanonicalHash.Compute(items) };
    }
}
