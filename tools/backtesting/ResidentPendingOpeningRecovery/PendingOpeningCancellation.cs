using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace Ifm.ResidentPendingOpeningRecovery;

/// <summary>One cancelled, never-filled opening. No strategy, execution actor, grant issue or accounting correction.</summary>
public sealed record PendingOpeningCancellationInput(Guid OriginalRunId, long Generation, DateTime BusinessUtc,
    int PortfolioId, int FundId, int BookId, Guid GrantId, Guid OwnerGeneration, long BrokerOwnerEpoch,
    long BrokerCommitRevision, Guid OpeningOperationId, string BrokerOrderId, int OrderRevision,
    Guid CancellationOperationId, string Contract, decimal ExpectedCash);

public sealed record PendingOpeningCancellationProof(BrokerSubmissionRecovery Before,
    BrokerSubmissionRecovery Cancelled, BrokerDispatchReceipt Dispatch,
    RetireEsDailyStandingGrantCommand RetirementIntent, EsDailyStandingGrantRetiredEvent Retired,
    BrokerSubmissionOwnership ReleasedOwner, decimal CashAfter, int TimerCallbacks)
{
    public string Scope => "OneNeverFilledOpeningCancellationAndStandingGrantRetirementOnly";
    public bool StrategyReplay => false;
    public bool NewOrder => false;
    public bool FullCrashRecoveryQualified => false;
}

public static class PendingOpeningCancellation
{
    /// <summary>Caller must establish exact exclusive ownership and an owned isolated target first.
    /// This method neither provisions resources nor opens the original broker ledger itself.</summary>
    public static async Task<PendingOpeningCancellationProof> RunAsync(PendingOpeningCancellationInput input,
        BacktestingNormalFinancialSettings settings, IPostgresEventTransaction transactions,
        ReplayTimeProvider clock, ITradeBroker broker,
        Func<string, object, CancellationToken, Task> persistEvidence, CancellationToken token)
    {
        if(input.OriginalRunId==Guid.Empty||input.Generation<=0||input.BusinessUtc.Kind!=DateTimeKind.Utc||
           clock.Identity.RunId!=input.OriginalRunId||clock.Identity.Generation!=input.Generation||
           clock.GetUtcNow().UtcDateTime!=input.BusinessUtc||clock.ReplayFrameId is null||
           input.PortfolioId<=0||input.FundId<=0||input.BookId<=0||input.GrantId==Guid.Empty||input.OwnerGeneration==Guid.Empty||
           input.BrokerOwnerEpoch<=0||input.BrokerCommitRevision<=0||input.OpeningOperationId==Guid.Empty||
           input.CancellationOperationId==Guid.Empty||input.CancellationOperationId==input.OpeningOperationId||
           input.OrderRevision<=0||input.ExpectedCash<0||broker.Environment!=BrokerEnvironment.Emulator||
           !broker.SupportsAcknowledgedSubmissionRecovery||broker.AccountAlias!=settings.Account)
            throw new InvalidDataException("OPENING_CANCEL.EXACT_ORIGINAL_IDENTITY_REQUIRED");
        var grant=await new EsDailyStandingGrantStore(transactions).ReadActiveAsync(input.PortfolioId,input.GrantId,token);
        if(grant.OwnerGeneration!=input.OwnerGeneration||grant.AccountAlias!=settings.Account||grant.FundId!=input.FundId||
           grant.BookId!=input.BookId||grant.ExactContract!=input.Contract)
            throw new InvalidDataException("OPENING_CANCEL.ORIGINAL_GRANT_REQUIRED");
        var before=await broker.ReadSubmissionCoverageAsync(input.BrokerOwnerEpoch,128,token);
        RequireOriginal(input,settings,before,false);
        var cashBefore=await new FinancialAuthorityPreparationStore(transactions).ReadAsync(input.PortfolioId,token);
        if(cashBefore.Book.BookId!=input.BookId||await ReadBookCashAsync(transactions,input.BookId,token)!=input.ExpectedCash)
            throw new InvalidDataException("OPENING_CANCEL.ORIGINAL_CASH_AGREEMENT_REQUIRED");
        await persistEvidence("before-cancel.json",before,token);
        // A durable cancellation intent precedes even this broker mutation.
        var cancel=new BrokerCancelRequest(settings.Account,input.BrokerOrderId,input.CancellationOperationId,input.OrderRevision);
        await persistEvidence("cancellation-intent.json",cancel,token);
        var dispatch=await broker.CancelAsync(cancel,token);
        await persistEvidence("cancellation-dispatch.json",dispatch,token);
        if(dispatch.Outcome!=BrokerDispatchOutcome.AcceptedForDispatch)
            throw new InvalidOperationException("OPENING_CANCEL.DISPATCH_NOT_ACCEPTED");
        var callbacks=0;
        var cancelled=await broker.ReadSubmissionCoverageAsync(input.BrokerOwnerEpoch,128,token);
        var deadline=clock.GetUtcNow()+(settings.BrokerResponseLatency??TimeSpan.Zero)+TimeSpan.FromSeconds(1);
        while(!cancelled.Orders.Single().Cancelled)
        {
            token.ThrowIfCancellationRequested();
            var due=clock.NextTimerUtc??throw new InvalidOperationException("OPENING_CANCEL.NO_DURABLE_RESPONSE_TIMER");
            if(due>deadline||++callbacks>16)throw new InvalidOperationException("OPENING_CANCEL.BOUNDED_RESPONSE_NOT_FINAL");
            clock.AdvanceClockTo(due);clock.DispatchDueTimers(16);
            cancelled=await broker.ReadSubmissionCoverageAsync(input.BrokerOwnerEpoch,128,token);
        }
        RequireOriginal(input,settings,cancelled,true);
        await persistEvidence("cancelled-original-coverage.json",cancelled,token);
        var financial=await new FinancialAuthorityPreparationStore(transactions).ReadAsync(input.PortfolioId,token);
        if(await ReadBookCashAsync(transactions,input.BookId,token)!=input.ExpectedCash)
            throw new InvalidDataException("OPENING_CANCEL.CASH_CHANGED_WITHOUT_FILL");
        var entity=new FinancialExecutionId(input.PortfolioId,input.OwnerGeneration);var now=clock.GetUtcNow().UtcDateTime;
        var intent=new RetireEsDailyStandingGrantCommand{CommandId=input.OwnerGeneration,OperationId=input.OwnerGeneration,
            PortfolioId=input.PortfolioId,EntityId=entity,CorrelationId=input.CancellationOperationId,CausationId=input.OpeningOperationId,
            Subject=new(ActorType.Command,RetireEsDailyStandingGrantCommand.Actor,RetireEsDailyStandingGrantCommand.Verb,entity.Format()),
            ExpectedFinancialRevision=financial.Revision,RequestedAtUtc=now,ExpiresAtUtc=now.AddMinutes(2),
            Access=new("EsDailyPaper",["PortfolioAdministrator"]),Body=new(){GrantId=input.GrantId,
                ExpectedBrokerOwnerEpoch=input.BrokerOwnerEpoch,MinimumBrokerCommitRevision=cancelled.CommitRevision,
                MaximumRecoveryRecords=128,Reason="Isolated never-filled opening cancelled; original failed strategy Run preserved"}};
        intent=intent with{InputSha256=FinancialCanonicalHash.Request(intent)};
        await persistEvidence("retirement-intent.json",intent,token);
        var retired=await new EsDailyStandingGrantRetirement(transactions,broker).RetireAsync(intent,token);
        await persistEvidence("retired-standing-grant.json",retired,token);
        var released=await broker.ReadSubmissionOwnershipAsync(token);
        var after=await new FinancialAuthorityPreparationStore(transactions).ReadAsync(input.PortfolioId,token);
        if(released.ExclusiveOwnerActive||released.OwnerEpoch<=input.BrokerOwnerEpoch||await ReadBookCashAsync(transactions,input.BookId,token)!=input.ExpectedCash)
            throw new InvalidOperationException("OPENING_CANCEL.FLAT_RETIREMENT_UNCONFIRMED");
        return new(before,cancelled,dispatch,intent,retired,released,await ReadBookCashAsync(transactions,input.BookId,token),callbacks);
    }

    // Same read-only book cash definition used by normal StandingGrantRetirement.
    // AvailableCash includes the still-active grant encumbrance and is not broker cash.
    static Task<decimal> ReadBookCashAsync(IPostgresEventTransaction tx,int book,CancellationToken token)
        =>tx.ExecuteReadOnlySnapshotAsync(async(db,ct)=>Convert.ToDecimal(await db.ScalarAsync(
            "SELECT COALESCE(SUM(b.balance),0) FROM portfolio_financial.ledger_account_balance b JOIN portfolio_financial.ledger_account a ON a.book_id=b.book_id AND a.account_id=b.account_id WHERE b.book_id=$1 AND a.category='Cash'",[book],ct),System.Globalization.CultureInfo.InvariantCulture),token);
    static void RequireOriginal(PendingOpeningCancellationInput i,BacktestingNormalFinancialSettings s,
        BrokerSubmissionRecovery c,bool cancelled)
    {
        if(c.AccountAlias!=s.Account||c.OwnerEpoch!=i.BrokerOwnerEpoch||c.CommitRevision<i.BrokerCommitRevision||
           !c.Account.Complete||c.Account.AccountAlias!=s.Account||c.Account.Currency!="USD"||c.Account.CashBalance!=i.ExpectedCash||c.Account.Positions.Length!=0||c.Orders.Length!=1||
           c.Account.SourceSequence!=c.CommitRevision||c.Account.Generation!=c.BrokerGeneration||
           c.Observations.Any(x=>x.Kind is BrokerObservationKind.Execution or BrokerObservationKind.Commission)||
           c.Receipts.Any(r=>r.Outcome==BrokerDispatchOutcome.OutcomeUnknown))
            throw new InvalidDataException("OPENING_CANCEL.EXACT_UNFILLED_FLAT_COVERAGE_REQUIRED");
        var o=c.Orders[0];var id=o.Identity;
        if(o.Filled||o.FilledUnits!=0||o.Cancelled!=cancelled||o.Request.IsClosing||o.Request.OperationId!=i.OpeningOperationId||
           o.Request.BrokerOrderId!=i.BrokerOrderId||o.Revision!=i.OrderRevision||id is null||id.GrantId!=i.GrantId||
           id.PortfolioId!=i.PortfolioId||id.FundId!=i.FundId||id.OwnerEpoch!=i.BrokerOwnerEpoch||o.Request.Legs.Length!=1||o.Request.Legs[0].ContractId!=i.Contract)
            throw new InvalidDataException("OPENING_CANCEL.ORIGINAL_SINGLE_OPENING_REQUIRED");
        if(cancelled&&!c.Observations.Any(x=>x.Kind==BrokerObservationKind.Cancelled&&x.ExecutionFinal&&
            x.BrokerOrderId==i.BrokerOrderId&&x.OperationId==i.CancellationOperationId))
            throw new InvalidDataException("OPENING_CANCEL.FINAL_CANCEL_ACK_REQUIRED");
    }
}
