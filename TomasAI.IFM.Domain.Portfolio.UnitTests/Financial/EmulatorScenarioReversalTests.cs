using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Financial;

public sealed class EmulatorScenarioReversalTests
{
    static LedgerPostingRule Rule => new(Guid.NewGuid(),1,"rule",LedgerTransactionKind.Reversal,new(1,1),new(2,1),false);
    static EmulatorScenarioReversal.OriginalJournal Original(LedgerTransactionKind kind, decimal amount, long journal) => new(journal,new string('A',64),Math.Abs(amount),
        new() {BookId=1,FundId=701,Currency="USD",TransactionKind=kind,Amount=amount,ValueDate=new(2026,11,6),Source=new(){OrderId=3201,TradeId=3003}});

    [Fact]
    public void Complete_reversal_keeps_original_journals_and_uses_their_magnitude_including_fees()
    {
        var originals = new[]{Original(LedgerTransactionKind.TradeSettlement,-15600,1),Original(LedgerTransactionKind.Commission,1.30m,2),Original(LedgerTransactionKind.RealizedPnl,896.50m,3)};
        var operation=Guid.NewGuid();var at=new DateTime(2026,11,28,18,0,0,DateTimeKind.Utc);var rule=Rule;
        var first=EmulatorScenarioReversal.Create(originals,rule,operation,at);
        var retry=EmulatorScenarioReversal.Create(originals.Reverse().ToArray(),rule,operation,at);
        Assert.Equal(first.ManifestHash,retry.ManifestHash);
        Assert.Equal(new[]{15600m,1.30m,896.50m},first.Items.Select(x=>x.Amount));
        Assert.Equal(new long?[]{1,2,3},first.Items.Select(x=>x.RelatedJournalId));
        Assert.All(first.Items,x=>Assert.Equal(LedgerTransactionKind.Reversal,x.TransactionKind));
        Assert.All(first.Items,x=>Assert.Equal(3003,x.Source.TradeId));
        Assert.Equal(-15600,originals[0].Posting.Amount);
        Assert.Equal(3,first.Items.Select(x=>x.Source.SourceEventId).Distinct().Count());
    }

    [Fact]
    public void Full_reversal_swaps_every_original_debit_and_credit_without_repricing()
    {
        var rule=Rule;var posting=EmulatorScenarioReversal.Create([Original(LedgerTransactionKind.RealizedPnl,896.50m,1)],rule,Guid.NewGuid(),DateTime.UtcNow).Items[0];
        PlannedLedgerLine[] lines=[new(1,new(1,1),701,896.50m,0,3201,3003,"cash"),new(2,new(6,1),701,0,896.50m,3201,3003,"pnl")];
        var reversed=LedgerPostingModel.Calculate(posting,rule,0,lines,896.50m);
        Assert.Equal(lines.Select(x=>x.Credit),reversed.Lines.Select(x=>x.Debit));
        Assert.Equal(lines.Select(x=>x.Debit),reversed.Lines.Select(x=>x.Credit));
    }

    [Fact]
    public void Duplicate_or_incomplete_journals_cannot_be_reconciled()
    {
        var original=Original(LedgerTransactionKind.TradeSettlement,100,1);
        Assert.Throws<ArgumentException>(()=>EmulatorScenarioReversal.Create([original,original],Rule,Guid.NewGuid(),DateTime.UtcNow));
        Assert.Throws<ArgumentException>(()=>EmulatorScenarioReversal.Create([original with{DebitTotal=0}],Rule,Guid.NewGuid(),DateTime.UtcNow));
        Assert.Throws<ArgumentException>(()=>EmulatorScenarioReversal.Create([original with{Posting=original.Posting with{TransactionKind=LedgerTransactionKind.Reversal}}],Rule,Guid.NewGuid(),DateTime.UtcNow));
    }
}
