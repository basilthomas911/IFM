using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Time;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Explicit isolated replay capability; never inferred from a Development file or clock date.</summary>
public sealed class EsDailyReplayExecutionBinding
{
    public TimeProvider Clock { get; }
    public IReplayBusinessScheduler Scheduler { get; }
    public Guid RunId { get; }
    public string Account { get; }
    public int Portfolio { get; }
    public int Fund { get; }
    public EsDailyExecutionPlan? Plan { get; private set; }

    public EsDailyReplayExecutionBinding(TimeProvider clock, IReplayBusinessScheduler scheduler, string account, int portfolio, int fund)
    {
        if (clock is not IMessageFrameClockIdentity { RunId: { } run } || run == Guid.Empty ||
            !ReferenceEquals(clock,scheduler.BusinessClock) || string.IsNullOrWhiteSpace(account) || portfolio <= 0 || fund <= 0)
            throw new InvalidOperationException("BACKTEST.EXECUTION.BINDING_INVALID");
        Clock=clock; Scheduler=scheduler; RunId=run; Account=account; Portfolio=portfolio; Fund=fund;
    }

    public void Bind(EsDailyExecutionPlan plan)
    {
        if (Plan is not null || plan.SetId != RunId || plan.Account != Account || plan.Portfolio != Portfolio ||
            plan.Fund != Fund || !plan.Automatic || plan.ExpectedAssignmentRevision <= 0)
            throw new InvalidOperationException("BACKTEST.EXECUTION.PLAN_MISMATCH");
        Plan=plan;
    }

    public EsDailyDevelopmentAccountBinding AccountBinding(EsDailyExecutionPlan plan, FinancialBookConfiguration book,
        EsDailySingleActorExecutionProfile draft)
    {
        if (Plan != plan || book.PortfolioId != Portfolio || book.BookId != plan.Book || book.Currency != "USD" ||
            book.Environment != "Emulator" || book.ExecutionAccountReference != plan.FinancialReference ||
            draft.GrantId != plan.GrantId || draft.OwnerGeneration != plan.OwnerGeneration || draft.ExactContract != plan.Contract)
            throw new InvalidOperationException("BACKTEST.EXECUTION.ACCOUNT_MISMATCH");
        return new(Portfolio,book.BookId,Fund,book.ExecutionAccountReference,Account,plan.GrantId,plan.OwnerGeneration,
            draft.PolicyManifestHash,plan.Contract);
    }
}
