using Ifm.SnapshotFinancialRamRecoveryHost;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

public sealed class RamRetainedPrincipalReversalPhaseTests
{
    static readonly DateTime Now=new(2026,11,4,14,30,8,DateTimeKind.Utc);
    static RamRetainedFinancialRecoveryBinding Binding()=>RamRetainedPrincipalAccountingTests.Binding() with{RecoveryBusinessUtc=Now};
    static RamRetainedAccountingCorrectionContract Correction(RamRetainedFinancialRecoveryBinding b)=>new(
        RamRetainedAccountingCorrectionContract.Version,b.OriginalRunId,b.PortfolioId,b.BookId,b.FundId,b.GrantId,b.OpeningOperationId,
        Guid.NewGuid(),2,new('b',64),300112.50m,new(new("D:\\IFM\\unexecuted-opening.json",1,new('a',64)),new('a',64),new('c',64)),
        new("D:\\IFM\\unexecuted-readback.json",1,new('d',64)),Guid.NewGuid(),Guid.Parse("cc9b1f3b-8210-609e-c30d-783cfac830b8"))
        {CommandDirectory="D:\\IFM\\unexecuted-correction-commands"};
    static LedgerPostingRule Rule(RamRetainedAccountingCorrectionContract c)
    {
        var rule=new LedgerPostingRule(c.ReversalRuleId,1,"",LedgerTransactionKind.Reversal,new(301,1),new(302,1),false);
        return rule with{ContentHash=FinancialCanonicalHash.Compute(rule)};
    }
    static FinancialJournal Original(RamRetainedAccountingCorrectionContract c)=>new(2,2,c.BookId,c.FundId,new(2026,11,4),c.OriginalPrincipalJournalHash,
        [new(1,304,1,c.FundId,300112.50m,0,"original-debit"),new(2,301,1,c.FundId,0,300112.50m,"original-credit")]);
    static FinancialPostingConfiguration Configuration(RamRetainedFinancialRecoveryBinding b,LedgerPostingRule rule)=>new(
        b.BookId,b.FundId,new(),[rule],true,DateOnly.FromDateTime(b.RecoveryBusinessUtc));

    [Fact] public void Existing_typed_reversal_rule_is_used_without_configuration_change()
    {
        var b=Binding();var c=Correction(b);var rule=Rule(c);
        Assert.Equal(10,(int)LedgerTransactionKind.Reversal);
        Assert.Equal(rule,RamRetainedPrincipalReversalPhase.RequireExistingReversalRule(b,c,Configuration(b,rule)));
        var command=RamRetainedPrincipalReversalPhase.BuildCommand(b,c,rule,new(),8,Now);
        RamRetainedPrincipalReversalPhase.RequireCommand(b,c,rule,command);
        Assert.Equal(LedgerTransactionKind.Reversal,command.Body.Items.Single().TransactionKind);
        Assert.Equal(2,command.Body.Items.Single().RelatedJournalId);
        Assert.Empty(command.Body.Items.Single().Lines);Assert.Null(command.Body.ExecutionCapacity);
        Assert.Contains("LedgerReverse",command.Access.Roles);
    }

    [Theory][InlineData("missing")][InlineData("wrong-kind")][InlineData("wrong-rule")][InlineData("closed-period")]
    public void A_different_rule_or_closed_period_cannot_authorize_correction(string fault)
    {
        var b=Binding();var c=Correction(b);var rule=Rule(c);var config=Configuration(b,rule);
        config=fault switch{"missing"=>config with{Rules=[]},"wrong-kind"=>config with{Rules=[rule with{Kind=LedgerTransactionKind.Adjustment}]},
            "wrong-rule"=>config with{Rules=[rule with{RuleId=Guid.NewGuid()}]},_=>config with{PeriodOpen=false}};
        Assert.Throws<InvalidDataException>(()=>RamRetainedPrincipalReversalPhase.RequireExistingReversalRule(b,c,config));
    }

    [Theory][InlineData("hash")][InlineData("fund")][InlineData("book")][InlineData("amount")][InlineData("accounts")]
    public void Only_the_exact_original_principal_journal_can_be_reversed(string fault)
    {
        var b=Binding();var c=Correction(b);var original=Original(c);
        Assert.Equal(301,RamRetainedPrincipalReversalPhase.RequireOriginalJournal(c,original).CashId);
        original=fault switch{"hash"=>original with{JournalHash=new('e',64)},"fund"=>original with{FundId=999},"book"=>original with{BookId=999},
            "amount"=>original with{Entries=[original.Entries[0] with{Debit=1},original.Entries[1]]},
            _=>original with{Entries=[original.Entries[0] with{AccountId=302},original.Entries[1]]}};
        Assert.Throws<InvalidDataException>(()=>RamRetainedPrincipalReversalPhase.RequireOriginalJournal(c,original));
    }

    [Theory][InlineData("journal")][InlineData("amount")][InlineData("source")][InlineData("kind")]
    public void A_rehashed_changed_correction_command_is_still_rejected(string fault)
    {
        var b=Binding();var c=Correction(b);var rule=Rule(c);var command=RamRetainedPrincipalReversalPhase.BuildCommand(b,c,rule,new(),8,Now);var item=command.Body.Items[0];
        item=fault switch{"journal"=>item with{RelatedJournalId=3},"amount"=>item with{Amount=1},"source"=>item with{Source=item.Source with{SourceEventId=Guid.NewGuid()}},_=>item with{TransactionKind=LedgerTransactionKind.Adjustment}};
        command=command with{Body=command.Body with{Items=[item],ManifestHash=FinancialCanonicalHash.Compute(new[]{item})}};
        command=command with{InputSha256=FinancialCanonicalHash.Request(command)};
        Assert.Throws<InvalidDataException>(()=>RamRetainedPrincipalReversalPhase.RequireCommand(b,c,rule,command));
    }

    [Fact] public void Actual_reversal_model_restores_cash_and_asset_without_reversing_the_fee()
    {
        var b=Binding();var c=Correction(b);var rule=Rule(c);var command=RamRetainedPrincipalReversalPhase.BuildCommand(b,c,rule,new(),8,Now);var old=Original(c);
        var originalLines=old.Entries.Select(e=>new PlannedLedgerLine(e.Ordinal,new(e.AccountId,e.AccountVersion),e.FundId,e.Debit,e.Credit,b.OpeningOrderId,b.TradeId,e.SourceLineReference)).ToArray();
        var plan=LedgerPostingModel.Calculate(command.Body.Items[0],rule,0,originalLines,300112.50m);
        var cash=plan.Lines.Single(l=>l.Account.AccountId==301);var asset=plan.Lines.Single(l=>l.Account.AccountId==304);
        Assert.Equal(300112.50m,cash.Debit);Assert.Equal(0m,cash.Credit);Assert.Equal(300112.50m,asset.Credit);Assert.Equal(0m,asset.Debit);
        Assert.Equal(99999m,-200113.50m+cash.Debit-cash.Credit);Assert.Equal(0m,300112.50m+asset.Debit-asset.Credit);
        Assert.Equal(101248m,99999m+1250m-1m);Assert.DoesNotContain(plan.Lines,l=>l.Account.AccountId==303);
    }

    [Fact] public void Saved_reversal_cut_is_reused_after_the_actual_close_changes_current_cash()
    {
        var b=Binding();var c=Correction(b);
        var actual=new LedgerPostingBatchCompletedEvent{PortfolioId=b.PortfolioId,OperationId=c.ReversalOperationId,
            Receipt=new(){OperationId=c.ReversalOperationId,BookId=b.BookId,FinancialRevision=9,Items=[new(){JournalId=4,TransactionId=4}]}};
        var saved=new RamRetainedAccountingCorrectionReceipt(b.OriginalRunId,c.ReversalOperationId,2,c.OriginalPrincipalJournalHash,4,9,99999,0,actual);
        RamRetainedPrincipalReversalPhase.RequireSavedReceipt(b,c,saved,actual,99999);
        // This validates the immutable revision-9 cut rather than the later closing cash of 101248.
        Assert.Throws<InvalidDataException>(()=>RamRetainedPrincipalReversalPhase.RequireSavedReceipt(b,c,saved with{CashAfterReversal=101248},actual,99999));
        Assert.Throws<InvalidDataException>(()=>RamRetainedPrincipalReversalPhase.RequireSavedReceipt(b,c,saved with{ReversalOperationId=Guid.NewGuid()},actual,99999));
    }
}
