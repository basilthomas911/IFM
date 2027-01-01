using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace Ifm.SnapshotFinancialRamRecoveryHost;

/// <summary>Reviewed correction through the existing configured Reversal rule. No configuration,
/// adjustment, capital, order or original-record rewrite is performed.</summary>
public static class RamRetainedPrincipalReversalPhase
{
    public sealed record PrincipalAccounts(int CashId,long CashVersion,int AssetId,long AssetVersion);

    public static async Task<RamRetainedAccountingCorrectionReceipt> EnsureAsync(
        RamRetainedFinancialRecoveryBinding binding,RamRetainedFinancialExecutionServices services,
        RamRetainedAccountingCorrectionContract correction,CancellationToken token)
    {
        correction.Require(binding);
        var api=services.FinancialApi??throw new InvalidOperationException("RECOVERY.CORRECTION.NORMAL_FINANCIAL_API_REQUIRED");
        var opening=await ReadOpeningAsync(binding,services,correction,token).ConfigureAwait(false);
        var grant=RamRecoveryFiles.ReadJson<EsDailyExecutionGrant>(binding.OriginalGrant.Path,1048576);
        if(grant.InitialAccountCash<=0||grant.GrantId!=binding.GrantId||grant.CapitalPolicy is not null)Fail();
        var scope=new FinancialReadScope{PortfolioId=binding.PortfolioId,FundId=binding.FundId,
            Access=new("RetainedAccountingCorrection",["PortfolioAdministrator","LedgerRead","LedgerPost","LedgerReverse"],[binding.PortfolioId])};
        var queries=new FinancialQueryStore(services.Transactions,timeProvider:services.BusinessClock);
        var journal=await queries.ReadAsync(scope,new GetJournalRequest(correction.OriginalPrincipalJournalId),token).ConfigureAwait(false);
        var accounts=RequireOriginalJournal(correction,journal.Value);
        RequirePinnedJournal(binding,correction);
        var selected=await queries.ReadAsync(scope,new GetFinancialPostingConfigurationRequest(DateOnly.FromDateTime(binding.RecoveryBusinessUtc)),token).ConfigureAwait(false);
        var rule=RequireExistingReversalRule(binding,correction,selected.Value);
        var store=new PortfolioFinancialStore(services.Transactions);
        if(!RamRecoveryFiles.DirectoryExists(correction.CommandDirectory))RamRecoveryFiles.CreateDirectory(correction.CommandDirectory);
        var commandPath=Path.Combine(correction.CommandDirectory,"principal-reversal-command.json");
        var phasePath=Path.Combine(correction.CommandDirectory,"principal-reversal-completed.json");
        PostFundTransactionsCommand command;
        if(RamRecoveryFiles.Exists(commandPath))command=RamRecoveryFiles.ReadJson<PostFundTransactionsCommand>(commandPath,1048576);
        else
        {
            if(await store.ReadOperationAsync<LedgerPostingBatchCompletedEvent>(binding.PortfolioId,correction.ReversalOperationId,token:token).ConfigureAwait(false) is not null)Fail();
            command=BuildCommand(binding,correction,rule,selected.Value!.Authority,selected.FinancialRevision,services.BusinessClock.GetUtcNow().UtcDateTime);
            RamRecoveryFiles.WriteImmutable(commandPath,command);
        }
        RequireCommand(binding,correction,rule,command);
        var receipt=await store.ReadOperationAsync<LedgerPostingBatchCompletedEvent>(binding.PortfolioId,correction.ReversalOperationId,command.InputSha256,token).ConfigureAwait(false);
        if(receipt is null)
        {
            if(RamRecoveryFiles.Exists(phasePath)||await store.ReadOperationAsync<LedgerPostingBatchCompletedEvent>(binding.PortfolioId,correction.ClosingOperationId,token:token).ConfigureAwait(false) is not null)Fail();
            var prior=await services.Transactions.ExecuteReadOnlySnapshotAsync(async(db,ct)=>Convert.ToInt64(await db.ScalarAsync(
                "SELECT count(*) FROM portfolio_financial.ledger_journal WHERE portfolio_id=$1 AND book_id=$2 AND reversal_journal_id=$3;",
                [binding.PortfolioId,binding.BookId,correction.OriginalPrincipalJournalId],ct),CultureInfo.InvariantCulture),token).ConfigureAwait(false);
            if(prior!=0)Fail();
            var before=await queries.ReadAsync(scope,new GetAccountBalancesRequest(),token).ConfigureAwait(false);
            RequireBalances(before.Value,binding,accounts,grant.InitialAccountCash-opening.Principal-opening.Commission,opening.Principal,opening.Commission);
            MessageOrigins.ForPublication(command,services.BusinessClock);
            var accepted=await api.PostBatchAsync(command,token).ConfigureAwait(false);
            if(!accepted.Success)throw new InvalidOperationException("RECOVERY.CORRECTION.REVERSAL_REJECTED:"+accepted.ErrorMessage);
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromSeconds(30));
            while((receipt=await store.ReadOperationAsync<LedgerPostingBatchCompletedEvent>(binding.PortfolioId,correction.ReversalOperationId,command.InputSha256,deadline.Token).ConfigureAwait(false)) is null)
                await Task.Delay(TimeSpan.FromMilliseconds(50),TimeProvider.System,deadline.Token).ConfigureAwait(false);
        }
        RequireReceipt(binding,correction,command,receipt);
        var reversalId=receipt.Receipt.Items.Single().JournalId!.Value;
        var reversed=await queries.ReadAsync(scope,new GetJournalRequest(reversalId),token).ConfigureAwait(false);
        RequireReversalJournal(binding,correction,accounts,reversed.Value);
        var linked=await services.Transactions.ExecuteReadOnlySnapshotAsync(async(db,ct)=>Convert.ToInt64(await db.ScalarAsync(
            "SELECT count(*) FROM portfolio_financial.ledger_journal WHERE portfolio_id=$1 AND book_id=$2 AND fund_id=$3 AND journal_id=$4 AND operation_id=$5 AND kind=$6 AND reversal_journal_id=$7;",
            [binding.PortfolioId,binding.BookId,binding.FundId,reversalId,correction.ReversalOperationId,(int)LedgerTransactionKind.Reversal,correction.OriginalPrincipalJournalId],ct),CultureInfo.InvariantCulture),token).ConfigureAwait(false);
        if(linked!=1)Fail();
        var expectedCash=grant.InitialAccountCash-opening.Commission;
        if(RamRecoveryFiles.Exists(phasePath))
        {
            var saved=RamRecoveryFiles.ReadJson<RamRetainedAccountingCorrectionReceipt>(phasePath,1048576);
            RequireSavedReceipt(binding,correction,saved,receipt,expectedCash);
            return saved; // A later actual close changes current cash; preserve the original intermediate cut.
        }
        if(await store.ReadOperationAsync<LedgerPostingBatchCompletedEvent>(binding.PortfolioId,correction.ClosingOperationId,token:token).ConfigureAwait(false) is not null)Fail();
        var after=await queries.ReadAsync(scope,new GetAccountBalancesRequest(),token).ConfigureAwait(false);
        RequireBalances(after.Value,binding,accounts,expectedCash,0,opening.Commission);
        var trial=await queries.ReadAsync(scope with{FundId=null},new GetTrialBalanceRequest(),token).ConfigureAwait(false);
        if(trial.Value?.Balanced!=true)Fail();
        var result=new RamRetainedAccountingCorrectionReceipt(binding.OriginalRunId,correction.ReversalOperationId,
            correction.OriginalPrincipalJournalId,correction.OriginalPrincipalJournalHash,reversalId,receipt.Receipt.FinancialRevision,expectedCash,0,receipt);
        RamRecoveryFiles.WriteImmutable(phasePath,result);
        return result;
    }

    static async Task<RamRetainedPrincipalAccountingProof.OpeningFacts> ReadOpeningAsync(RamRetainedFinancialRecoveryBinding binding,
        RamRetainedFinancialExecutionServices services,RamRetainedAccountingCorrectionContract correction,CancellationToken token)
    {
        RamRecoveryFiles.Verify(binding.OriginalGrant);RamRecoveryFiles.Verify(correction.OriginalOpening.OriginalOpeningCoverage);
        var coverage=RamRecoveryFiles.ReadJson<BrokerSubmissionRecovery>(correction.OriginalOpening.OriginalOpeningCoverage.Path,1048576);
        var facts=RamRetainedPrincipalAccountingProof.RequireOpening(binding,coverage);
        if(facts.Principal!=correction.OriginalPrincipalAmount||facts.EvidenceHash!=correction.OriginalOpening.OpeningEvidenceHash)Fail();
        var command=await new BrokerAccountingIntentStore(services.Transactions).ReadAsync(binding.PortfolioId,binding.OpeningOperationId,facts.EvidenceHash,token).ConfigureAwait(false);
        RamRetainedPrincipalAccountingProof.RequireCommand(binding,facts,command);
        if(correction.OriginalOpening.OpeningCommandTransportSha256.Length!=64||
            !new CommandAuditMessagePackCodec().Matches(command!,Convert.FromHexString(correction.OriginalOpening.OpeningCommandTransportSha256))||
            await new PortfolioFinancialStore(services.Transactions).ReadOperationAsync<LedgerPostingBatchCompletedEvent>(binding.PortfolioId,binding.OpeningOperationId,command!.InputSha256,token).ConfigureAwait(false) is null)Fail();
        return facts;
    }

    static void RequirePinnedJournal(RamRetainedFinancialRecoveryBinding binding,RamRetainedAccountingCorrectionContract correction)
    {
        RamRecoveryFiles.Verify(correction.OriginalJournalReadback);
        using var document=JsonDocument.Parse(RamRecoveryFiles.Read(correction.OriginalJournalReadback.Path,1048576));
        var matches=document.RootElement.GetProperty("journals").EnumerateArray().Where(j=>j.GetProperty("journal_id").GetInt64()==correction.OriginalPrincipalJournalId).ToArray();
        if(matches.Length!=1)Fail();var original=matches[0];
        if(original.GetProperty("journal_hash").GetString()!=correction.OriginalPrincipalJournalHash||original.GetProperty("operation_id").GetGuid()!=binding.OpeningOperationId||
            original.GetProperty("portfolio_id").GetInt32()!=binding.PortfolioId||original.GetProperty("book_id").GetInt32()!=binding.BookId||
            original.GetProperty("fund_id").GetInt32()!=binding.FundId||original.GetProperty("kind").GetInt32()!=(int)LedgerTransactionKind.TradeSettlement)Fail();
    }

    public static PrincipalAccounts RequireOriginalJournal(RamRetainedAccountingCorrectionContract correction,FinancialJournal? journal)
    {
        if(journal is null||journal.JournalId!=correction.OriginalPrincipalJournalId||journal.TransactionId<=0||journal.BookId!=correction.BookId||journal.FundId!=correction.FundId||
            journal.JournalHash!=correction.OriginalPrincipalJournalHash||journal.Entries.Length!=2)Fail();
        var debit=journal!.Entries.SingleOrDefault(e=>e.Debit==correction.OriginalPrincipalAmount&&e.Credit==0);
        var credit=journal.Entries.SingleOrDefault(e=>e.Credit==correction.OriginalPrincipalAmount&&e.Debit==0);
        if(debit is null||credit is null||debit.AccountId!=304||credit.AccountId!=301||debit.AccountVersion!=1||credit.AccountVersion!=1||debit.FundId!=correction.FundId||credit.FundId!=correction.FundId)Fail();
        return new(credit!.AccountId,credit.AccountVersion,debit!.AccountId,debit.AccountVersion);
    }

    public static LedgerPostingRule RequireExistingReversalRule(RamRetainedFinancialRecoveryBinding binding,
        RamRetainedAccountingCorrectionContract correction,FinancialPostingConfiguration? configuration)
    {
        if(configuration is null||configuration.BookId!=binding.BookId||configuration.FundId!=binding.FundId||!configuration.PeriodOpen||configuration.AccountingDate!=DateOnly.FromDateTime(binding.RecoveryBusinessUtc))Fail();
        var rules=configuration!.Rules.Where(r=>r.Kind==LedgerTransactionKind.Reversal).ToArray();
        if(rules.Length!=1||rules[0].RuleId!=correction.ReversalRuleId||rules[0].Version!=1||rules[0].RequiresConfirmedMovement||
            rules[0].ContentHash!=FinancialCanonicalHash.Compute(rules[0] with{ContentHash=""}))Fail();
        return rules[0];
    }

    public static PostFundTransactionsCommand BuildCommand(RamRetainedFinancialRecoveryBinding binding,
        RamRetainedAccountingCorrectionContract correction,LedgerPostingRule rule,FinancialAuthorityReference authority,long financialRevision,DateTime now)
    {
        correction.Require(binding);
        var item=new LedgerPostingRequest{BookId=binding.BookId,FundId=binding.FundId,TransactionKind=LedgerTransactionKind.Reversal,
            AccountingDate=DateOnly.FromDateTime(binding.RecoveryBusinessUtc),ValueDate=DateOnly.FromDateTime(binding.RecoveryBusinessUtc),Currency="USD",Amount=correction.OriginalPrincipalAmount,
            Description="Reviewed reversal of erroneous futures principal settlement; original fee and history retained.",
            Source=new(){System="RetainedAccountingCorrection",SourceEntityId=$"{binding.OriginalRunId:N}/journal/{correction.OriginalPrincipalJournalId}",SourceEventId=correction.ReversalOperationId,
                SourceSequence=correction.OriginalPrincipalJournalId,SourceContentHash=correction.OriginalJournalReadback.Sha256,OccurredAtUtc=binding.RecoveryBusinessUtc,OrderId=binding.OpeningOrderId,TradeId=binding.TradeId},
            PostingRule=new(){RuleId=rule.RuleId,Version=rule.Version,ContentHash=rule.ContentHash},RelatedJournalId=correction.OriginalPrincipalJournalId,Authority=authority};
        var command=new PostFundTransactionsCommand{CommandId=correction.ReversalOperationId,OperationId=correction.ReversalOperationId,PortfolioId=binding.PortfolioId,EntityId=new(binding.PortfolioId),
            Subject=new(ActorType.Command,PostFundTransactionsCommand.Actor,PostFundTransactionsCommand.Verb,binding.PortfolioId.ToString(CultureInfo.InvariantCulture)),
            CorrelationId=binding.OriginalRunId,CausationId=binding.OpeningOperationId,RequestedAtUtc=now,ExpiresAtUtc=now.AddMinutes(5),ExpectedFinancialRevision=financialRevision,
            Access=new("RetainedAccountingCorrection",["PortfolioAdministrator","LedgerPost","LedgerReverse"],[binding.PortfolioId]),
            Body=new(){BookId=binding.BookId,Items=[item],BatchSourceReference=$"ReviewedRetainedPrincipalCorrection/{binding.OriginalRunId:N}",ManifestHash=FinancialCanonicalHash.Compute(new[]{item})}};
        return command with{InputSha256=FinancialCanonicalHash.Request(command)};
    }

    public static void RequireCommand(RamRetainedFinancialRecoveryBinding binding,RamRetainedAccountingCorrectionContract correction,LedgerPostingRule rule,PostFundTransactionsCommand command)
    {
        if(command.CommandId!=correction.ReversalOperationId||command.OperationId!=correction.ReversalOperationId||command.PortfolioId!=binding.PortfolioId||command.CorrelationId!=binding.OriginalRunId||
            command.CausationId!=binding.OpeningOperationId||command.Body.BookId!=binding.BookId||command.Body.Items.Length!=1||command.InputSha256!=FinancialCanonicalHash.Request(command)||
            command.Body.ManifestHash!=FinancialCanonicalHash.Compute(command.Body.Items)||command.Body.ExecutionCapacity is not null)Fail();
        var i=command.Body.Items[0];
        if(i.TransactionKind!=LedgerTransactionKind.Reversal||i.RelatedJournalId!=correction.OriginalPrincipalJournalId||i.Amount!=correction.OriginalPrincipalAmount||i.BookId!=binding.BookId||i.FundId!=binding.FundId||
            i.Currency!="USD"||i.Lines.Length!=0||i.ExecutionGrantId is not null||i.CapacityReservationId is not null||i.PostingRule.RuleId!=rule.RuleId||i.PostingRule.Version!=rule.Version||i.PostingRule.ContentHash!=rule.ContentHash||
            i.Source.System!="RetainedAccountingCorrection"||i.Source.SourceEventId!=correction.ReversalOperationId||i.Source.SourceContentHash!=correction.OriginalJournalReadback.Sha256||i.Source.OrderId!=binding.OpeningOrderId||i.Source.TradeId!=binding.TradeId)Fail();
    }

    static void RequireReceipt(RamRetainedFinancialRecoveryBinding binding,RamRetainedAccountingCorrectionContract correction,PostFundTransactionsCommand command,LedgerPostingBatchCompletedEvent receipt)
    {
        if(receipt.PortfolioId!=binding.PortfolioId||receipt.OperationId!=correction.ReversalOperationId||receipt.InputHash!=command.InputSha256||receipt.Receipt.OperationId!=correction.ReversalOperationId||
            receipt.Receipt.BookId!=binding.BookId||receipt.Receipt.Items.Length!=1||receipt.Receipt.Items[0].JournalId is not >0||receipt.Receipt.Items[0].Source.SourceEventId!=correction.ReversalOperationId)Fail();
    }

    public static void RequireSavedReceipt(RamRetainedFinancialRecoveryBinding binding,RamRetainedAccountingCorrectionContract correction,
        RamRetainedAccountingCorrectionReceipt saved,LedgerPostingBatchCompletedEvent actual,decimal expectedCash)
    {
        if(saved.OriginalRunId!=binding.OriginalRunId||saved.ReversalOperationId!=correction.ReversalOperationId||saved.OriginalPrincipalJournalId!=correction.OriginalPrincipalJournalId||
            saved.OriginalPrincipalJournalHash!=correction.OriginalPrincipalJournalHash||saved.ReversalJournalId!=actual.Receipt.Items.Single().JournalId||saved.FinancialRevision!=actual.Receipt.FinancialRevision||
            saved.CashAfterReversal!=expectedCash||saved.AssetAfterReversal!=0||FinancialCanonicalHash.Compute(saved.ActualReversalReceipt)!=FinancialCanonicalHash.Compute(actual))Fail();
    }

    static void RequireReversalJournal(RamRetainedFinancialRecoveryBinding binding,RamRetainedAccountingCorrectionContract correction,PrincipalAccounts accounts,FinancialJournal? journal)
    {
        if(journal is null||journal.BookId!=binding.BookId||journal.FundId!=binding.FundId||journal.Entries.Length!=2||
            journal.Entries.Count(e=>e.AccountId==accounts.CashId&&e.AccountVersion==accounts.CashVersion&&e.Debit==correction.OriginalPrincipalAmount&&e.Credit==0&&e.FundId==binding.FundId)!=1||
            journal.Entries.Count(e=>e.AccountId==accounts.AssetId&&e.AccountVersion==accounts.AssetVersion&&e.Credit==correction.OriginalPrincipalAmount&&e.Debit==0&&e.FundId==binding.FundId)!=1)Fail();
    }

    static void RequireBalances(FinancialBalanceSnapshot? balances,RamRetainedFinancialRecoveryBinding binding,PrincipalAccounts accounts,decimal cash,decimal asset,decimal commission)
    {
        if(balances is null||balances.BookId!=binding.BookId||!balances.MigrationQualified||balances.Accounts.Where(a=>a.FundId==binding.FundId&&a.AccountId==accounts.CashId).Sum(a=>a.Balance)!=cash||
            balances.Accounts.Where(a=>a.FundId==binding.FundId&&a.AccountId==accounts.AssetId).Sum(a=>a.Balance)!=asset||
            balances.Accounts.Where(a=>a.FundId==binding.FundId&&a.AccountId==303).Sum(a=>a.Balance)!=commission)Fail();
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    static void Fail()=>throw new InvalidDataException("RECOVERY.EXACT_RETAINED_PRINCIPAL_REVERSAL_REQUIRED");
}

