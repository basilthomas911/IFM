using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotFinancialRamRecoveryHost;

/// <summary>Already-filled historical continuation after the reviewed principal reversal.
/// The original opening intent is preserved; only the existing close uses normal posting APIs.</summary>
public sealed class RamRetainedCorrectedCloseAccounting(RamRetainedFinancialRecoveryBinding binding,
    BacktestingNormalFinancialSettings settings,RamRetainedFinancialExecutionServices services,
    RamRetainedAccountingCorrectionContract correction,RamRetainedAccountingCorrectionReceipt actualCorrection)
{
    public async Task<int> ReconcileAsync(EsDailyExecutionGrant grant,BrokerSubmissionRecovery coverage,CancellationToken token)
    {
        correction.Require(binding);
        if(settings.FuturesCashPolicy!=FuturesCashAccountingPolicy.IntradayEsVariationMargin||grant.CapitalPolicy is not null||
            grant.GrantId!=binding.GrantId||grant.PortfolioId!=binding.PortfolioId||grant.BookId!=binding.BookId||grant.FundId!=binding.FundId||
            grant.AccountAlias!=binding.Account||services.FinancialApi is null)Fail();
        var original=await correction.OriginalOpening.ReadOriginalCommittedAsync(binding,settings,services.Transactions,token).ConfigureAwait(false);
        if(original!=RamRetainedPrincipalAccountingProof.RequireOpening(binding,coverage)||original.Principal!=correction.OriginalPrincipalAmount)Fail();
        RequireCorrectionReceipt(correction,actualCorrection,settings.InitialCapitalUsd-original.Commission);
        var durableCorrection=await new PortfolioFinancialStore(services.Transactions).ReadOperationAsync<LedgerPostingBatchCompletedEvent>(
            binding.PortfolioId,correction.ReversalOperationId,actualCorrection.ActualReversalReceipt.InputHash,token).ConfigureAwait(false);
        if(durableCorrection is null||FinancialCanonicalHash.Compute(durableCorrection)!=FinancialCanonicalHash.Compute(actualCorrection.ActualReversalReceipt))Fail();
        var linked=await services.Transactions.ExecuteReadOnlySnapshotAsync((db,ct)=>db.ScalarAsync(
            "SELECT count(*) FROM portfolio_financial.ledger_journal WHERE book_id=$1 AND fund_id=$2 AND operation_id=$3 AND reversal_journal_id=$4 AND journal_id=$5;",
            [binding.BookId,binding.FundId,correction.ReversalOperationId,correction.OriginalPrincipalJournalId,actualCorrection.ReversalJournalId],ct),token).ConfigureAwait(false);
        if(Convert.ToInt64(linked)!=1)Fail();
        var close=RequireExistingFilledClose(binding,correction,coverage);
        if(Math.Sign(close.Request.Legs[0].SignedQuantity)!=-Math.Sign(original.Principal))Fail();
        var id=close.Identity!;var request=close.Request;
        var facts=coverage.Observations.Where(o=>o.BrokerOrderId==request.BrokerOrderId).ToArray();
        var fill=facts.Single(o=>o.Kind==BrokerObservationKind.Execution);var fee=facts.Single(o=>o.Kind==BrokerObservationKind.Commission);
        var opening=original.Principal;
        var evidence=FinancialCanonicalHash.Compute(new{id,request,fill,fee,opening});
        evidence=FinancialCanonicalHash.Compute(new{OriginalEvidence=evidence,FuturesCashPolicy=settings.FuturesCashPolicy});
        var intents=new BrokerAccountingIntentStore(services.Transactions);
        var command=await intents.ReadAsync(id.PortfolioId,id.OperationId,evidence,token).ConfigureAwait(false);
        if(command is null){
            var date=DateOnly.FromDateTime(fill.OccurredAtUtc);
            var scope=new FinancialReadScope{PortfolioId=id.PortfolioId,FundId=id.FundId,Access=new("RetainedAccountingCorrection",["PortfolioAdministrator","LedgerPost"])};
            var selected=await new FinancialQueryStore(services.Transactions,timeProvider:services.BusinessClock).ReadAsync(scope,new GetFinancialPostingConfigurationRequest(date),token).ConfigureAwait(false);
            var definition=new TradeOrderDefinition{Id=new(id.PortfolioId,id.FundId,id.OrderId),BrokerEnvironment=TomasAI.IFM.Domain.Trade.Shared.BrokerEnvironment.Emulator,
                PositionType=TradeOrderPositionType.Closing,BrokerAccountAlias=binding.Account,RequiredCapital=request.RequiredCapital,
                PortfolioApprovalId=grant.GrantId,ValueDate=date,Components=[new(){ComponentId=fill.ComponentId,ReservedTradeId=id.TradeId,
                    StrategyKind=TradeStrategyKind.FuturesOutright,Legs=[new(){TradeLegId=fill.LegId,ContractId=fill.ContractId,CashMultiplier=50,
                        SignedQuantity=fill.SignedQuantity,AssetFamily=TradeAssetFamily.Futures}]}]};
            var execution=new ExecutionFillEvidence{ExecutionFillId=fill.ObservationId,ExecutionAttemptId=id.OperationId,ComponentId=fill.ComponentId,
                TradeLegId=fill.LegId,ContractId=fill.ContractId,SignedQuantity=fill.SignedQuantity,Price=fill.Price,FilledAtUtc=fill.OccurredAtUtc,
                Commission=fee.Commission,ExternalExecutionId=fill.ExternalExecutionId};
            var batch=BrokerExecutionAccountingModel.Create(new(selected.Value,definition,[execution],request.BrokerOrderId,fill.OccurredAtUtc,
                new Dictionary<Guid,decimal>{{fill.LegId,opening}},true));
            if(batch.Items.Any(i=>i.TransactionKind is not(LedgerTransactionKind.Commission or LedgerTransactionKind.RealizedPnl)))Fail();
            var now=services.BusinessClock.GetUtcNow().UtcDateTime;
            command=new(){CommandId=id.OperationId,OperationId=id.OperationId,CorrelationId=correction.ReversalOperationId,CausationId=fill.ObservationId,
                PortfolioId=id.PortfolioId,EntityId=new(id.PortfolioId),Access=scope.Access,
                Subject=new(ActorType.Command,PostFundTransactionsCommand.Actor,PostFundTransactionsCommand.Verb,id.PortfolioId.ToString()),
                ExpectedFinancialRevision=selected.FinancialRevision,RequestedAtUtc=now,ExpiresAtUtc=now.AddDays(1),Body=batch};
            command=await intents.ClaimAsync(command with{InputSha256=FinancialCanonicalHash.Request(command)},evidence,token).ConfigureAwait(false);
        }
        if(await new PortfolioFinancialStore(services.Transactions).ReadOperationAsync<LedgerPostingBatchCompletedEvent>(id.PortfolioId,id.OperationId,command.InputSha256,token).ConfigureAwait(false) is not null)return 0;
        MessageOrigins.ForPublication(command,services.BusinessClock);
        var posted=await services.FinancialApi.PostBatchAsync(command,token).ConfigureAwait(false);
        if(!posted.Success||await new PortfolioFinancialStore(services.Transactions).ReadOperationAsync<LedgerPostingBatchCompletedEvent>(
            id.PortfolioId,id.OperationId,command.InputSha256,token).ConfigureAwait(false) is null)Fail();
        return 1;
    }

    public static void RequireCorrectionReceipt(RamRetainedAccountingCorrectionContract c,RamRetainedAccountingCorrectionReceipt r,decimal expectedCash)
    {
        if(r.OriginalRunId!=c.OriginalRunId||r.ReversalOperationId!=c.ReversalOperationId||r.OriginalPrincipalJournalId!=c.OriginalPrincipalJournalId||
            r.OriginalPrincipalJournalHash!=c.OriginalPrincipalJournalHash||r.ReversalJournalId<=0||r.FinancialRevision<=0||
            r.CashAfterReversal!=expectedCash||r.AssetAfterReversal!=0||
            r.ActualReversalReceipt.OperationId!=c.ReversalOperationId||r.ActualReversalReceipt.PortfolioId!=c.PortfolioId)Fail();
    }

    public static BrokerRecoveredSubmission RequireExistingFilledClose(RamRetainedFinancialRecoveryBinding b,RamRetainedAccountingCorrectionContract c,BrokerSubmissionRecovery coverage)
    {
        if(coverage.AccountAlias!=b.Account||!coverage.Account.Complete||coverage.Account.Positions.Any(p=>p.SignedQuantity!=0)||coverage.Orders.Length!=2||
            coverage.Orders.Any(o=>!o.Filled||o.Cancelled)||coverage.Orders.Count(o=>o.Request.IsClosing)!=1||coverage.Receipts.Any(r=>r.Outcome==BrokerDispatchOutcome.OutcomeUnknown))Fail();
        var close=coverage.Orders.Single(o=>o.Request.IsClosing);var id=close.Identity;var request=close.Request;
        var facts=coverage.Observations.Where(o=>o.BrokerOrderId==request.BrokerOrderId).ToArray();
        var fills=facts.Where(o=>o.Kind==BrokerObservationKind.Execution).ToArray();var fees=facts.Where(o=>o.Kind==BrokerObservationKind.Commission).ToArray();
        if(id is null||id.OperationId!=c.ClosingOperationId||request.OperationId!=c.ClosingOperationId||id.GrantId!=b.GrantId||id.PortfolioId!=b.PortfolioId||id.FundId!=b.FundId||
            id.TradeId!=b.TradeId||id.DecisionId!=b.CloseDecisionId||request.AccountAlias!=b.Account||request.Legs.Length!=1||Math.Abs(request.Legs[0].SignedQuantity)!=1||
            request.Legs[0].ContractId!=b.Contract||request.Environment!=TomasAI.IFM.Application.TradeBroker.Contracts.BrokerEnvironment.Emulator||close.FilledUnits!=1||fills.Length!=1||fees.Length!=1)Fail();
        var fill=fills[0];var fee=fees[0];
        if(fill.OperationId!=request.OperationId||fee.OperationId!=request.OperationId||fill.AccountAlias!=b.Account||fee.AccountAlias!=b.Account||
            fill.ContractId!=b.Contract||fill.SignedQuantity!=request.Legs[0].SignedQuantity||fill.Price<=0||fill.ComponentId!=request.ComponentId||
            fill.LegId!=request.Legs[0].LegId||fill.ExternalExecutionId!=fee.ExternalExecutionId||fee.Commission<0)Fail();
        return close;
    }
    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    static void Fail()=>throw new InvalidDataException("RECOVERY.EXACT_DURABLE_CORRECTION_AND_FILLED_CLOSE_REQUIRED");
}
