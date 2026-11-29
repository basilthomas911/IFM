using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Query.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Financial;

public sealed class LegacyRealizationCashReclassificationTests
{
    static LedgerPostingRule Rule(LedgerTransactionKind kind,int debit,int credit,int version=1) => new(Guid.NewGuid(),version,"rule",kind,new(debit,1),new(credit,1),true);
    static LegacyRealizationCashReclassification.OriginalJournal Original(int id,int trade,decimal amount,LedgerPostingRule legacy) =>
        new(id,new string('A',64),new(){BookId=1,FundId=701,Currency="USD",Amount=amount,TransactionKind=LedgerTransactionKind.RealizedPnl,
            AccountingDate=new(2026,11,6),ValueDate=new(2026,11,6),PostingRule=new(){RuleId=legacy.RuleId,Version=legacy.Version,ContentHash=legacy.ContentHash},
            Source=new(){TradeId=trade,OrderId=trade,SourceEventId=Guid.NewGuid(),SourceContentHash=new string('B',64)}},amount,0,amount);

    [Fact]
    public void Gains_losses_and_partial_closes_reclassify_cash_by_275_without_moving_income_or_fees()
    {
        var legacy=Rule(LedgerTransactionKind.RealizedPnl,1,6);var settlement=Rule(LedgerTransactionKind.TradeSettlement,4,1);
        var current=Rule(LedgerTransactionKind.RealizedPnl,4,6,2);
        var originals=new[]{Original(1,1501,-347.50m,legacy),Original(2,2103,-17.50m,legacy),Original(3,2602,77.50m,legacy),
            Original(4,2802,-12.50m,legacy),Original(5,2802,25m,legacy)};
        var at=new DateTime(2026,11,28,20,0,0,DateTimeKind.Utc);var operation=Guid.NewGuid();
        var batch=LegacyRealizationCashReclassification.Create(originals,legacy,settlement,current,operation,at);
        Assert.Equal(batch.ManifestHash,LegacyRealizationCashReclassification.Create(originals.Reverse().ToArray(),legacy,settlement,current,operation,at).ManifestHash);
        Assert.Equal(5,batch.Items.Select(x=>x.Source.SourceEventId).Distinct().Count());
        decimal cash=0;
        foreach(var item in batch.Items)
        {
            Assert.Equal(LedgerTransactionKind.TradeSettlement,item.TransactionKind);
            var original=originals.Single(x=>x.JournalId==item.RelatedJournalId);
            Assert.Equal(original.Posting.Amount,item.Amount);
            var lines=LedgerPostingModel.Calculate(item,settlement).Lines;
            var cashDelta=lines.Where(x=>x.Account.AccountId==1).Sum(x=>x.Debit-x.Credit);
            var assetDelta=lines.Where(x=>x.Account.AccountId==4).Sum(x=>x.Debit-x.Credit);
            Assert.Equal(-original.CashMovement,cashDelta);Assert.Equal(original.CashMovement,assetDelta);
            Assert.DoesNotContain(lines,x=>x.Account.AccountId is 3 or 6);
            cash+=cashDelta;
        }
        Assert.Equal(275,cash);
        var rows=originals.Select(x=>new FinancialTransactionRow(x.JournalId,Guid.NewGuid(),x.JournalId,1,x.Posting,x.JournalId)).ToArray();
        var corrected=rows.Concat(batch.Items.Select((item,i)=>new FinancialTransactionRow(100+i,operation,10,i+1,item,100+i))).ToArray();
        var range=new GetFundPerformanceMetricsRequest(new(2026,1,1),new(2026,11,28));
        Assert.Equal(FundPerformanceMetricsCalculator.Calculate(rows,range),FundPerformanceMetricsCalculator.Calculate(corrected,range));
        Assert.Equal(-275,FundPerformanceMetricsCalculator.Calculate(corrected,range).PnlAmount);
    }

    [Theory]
    [InlineData("cash")] [InlineData("asset")] [InlineData("income")] [InlineData("scope")] [InlineData("hash")]
    public void Unqualified_original_evidence_is_rejected(string invalid)
    {
        var legacy=Rule(LedgerTransactionKind.RealizedPnl,1,6);var original=Original(1,1501,-347.50m,legacy);
        original=invalid switch {"cash"=>original with{CashMovement=0},"asset"=>original with{AssetMovement=1},
            "income"=>original with{RealizedIncome=0},"scope"=>original with{Posting=original.Posting with{FundId=0}},
            _=>original with{JournalHash="invalid"}};
        Assert.Throws<ArgumentException>(()=>LegacyRealizationCashReclassification.Create([original],legacy,
            Rule(LedgerTransactionKind.TradeSettlement,4,1),Rule(LedgerTransactionKind.RealizedPnl,4,6,2),Guid.NewGuid(),DateTime.UtcNow));
    }

    [Fact]
    public void Already_correct_asset_realizations_and_duplicate_originals_cannot_be_reclassified()
    {
        var legacy=Rule(LedgerTransactionKind.RealizedPnl,1,6);var current=Rule(LedgerTransactionKind.RealizedPnl,4,6,2);
        var settlement=Rule(LedgerTransactionKind.TradeSettlement,4,1);var original=Original(1,1501,-347.50m,legacy);
        Assert.Throws<ArgumentException>(()=>LegacyRealizationCashReclassification.Create([original],current,settlement,current,Guid.NewGuid(),DateTime.UtcNow));
        Assert.Throws<ArgumentException>(()=>LegacyRealizationCashReclassification.Create([original,original],legacy,settlement,current,Guid.NewGuid(),DateTime.UtcNow));
    }
}
