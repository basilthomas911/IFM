using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Time;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Explicit isolated replay capability; never inferred from a Development file or clock date.</summary>
public sealed class EsDailyReplayExecutionBinding
{
    public TimeProvider Clock { get; }
    public IReplayBusinessScheduler Scheduler { get; }
    public Guid RunId { get; }
    public Guid ConfigurationId { get; }
    public string Account { get; }
    public int Portfolio { get; }
    public int Fund { get; }
    public EsDailyExecutionPlan? Plan { get; private set; }
    Func<IDisposable>? materialScope;
    public void BindMaterialScope(Func<IDisposable> enter)
    {
        ArgumentNullException.ThrowIfNull(enter);
        if (RamSource is null) throw new InvalidOperationException("BACKTEST.EXECUTION.RAM_SOURCE_REQUIRED");
        var prior = Interlocked.CompareExchange(ref materialScope, enter, null);
        if (prior is not null && !ReferenceEquals(prior, enter)) throw new InvalidOperationException("BACKTEST.EXECUTION.MATERIAL_SCOPE_ALREADY_BOUND");
    }
    public IDisposable EnterMaterialScope() => (Volatile.Read(ref materialScope)
        ?? throw new InvalidOperationException("BACKTEST.EXECUTION.ACTUAL_MATERIAL_SCOPE_REQUIRED"))();
    EsDailyRamSource? ramSource;
    public EsDailyRamSource? RamSource=>Volatile.Read(ref ramSource);
    public void BindRamSource(EsDailyRamSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if(source.Identity.RunId!=RunId||source.Identity.Kind!=EsDailyRamSourceKind.PreparedHistorical||source.Identity.Session.ScopeId!=RunId)
            throw new InvalidDataException("BACKTEST.EXECUTION.RAM_SOURCE_SCOPE");
        if(SnapshotSource is not null)throw new InvalidOperationException("BACKTEST.EXECUTION.SOURCE_KIND_ALREADY_BOUND");
        var prior=Interlocked.CompareExchange(ref ramSource,source,null);
        if(prior is not null&&!ReferenceEquals(prior,source))throw new InvalidOperationException("BACKTEST.EXECUTION.RAM_SOURCE_ALREADY_BOUND");
    }
    EsDailySnapshotReplaySourceBinding? snapshotSource;
    public EsDailySnapshotReplaySourceBinding? SnapshotSource => Volatile.Read(ref snapshotSource);
    /// <summary>Explicit finite original-source recipe installed before protection admission. Never inferred from legacy checkpoints.</summary>
    public void BindSnapshotSource(EsDailySessionEntityId session, Guid journalEpoch, EsDailyJournalReadLimits limits)
    {
        if(RamSource is not null)throw new InvalidOperationException("BACKTEST.EXECUTION.SOURCE_KIND_ALREADY_BOUND");
        var value=new EsDailySnapshotReplaySourceBinding(session,journalEpoch,limits);value.Validate();
        var prior=Interlocked.CompareExchange(ref snapshotSource,value,null);
        if(prior is not null&&prior!=value)throw new InvalidOperationException("BACKTEST.EXECUTION.SNAPSHOT_SOURCE_ALREADY_BOUND");
    }

    public EsDailyReplayExecutionBinding(TimeProvider clock, IReplayBusinessScheduler scheduler, string account, int portfolio, int fund)
        :this(clock,scheduler,account,portfolio,fund,clock is IMessageFrameClockIdentity identity?identity.RunId??Guid.Empty:Guid.Empty){}

    public EsDailyReplayExecutionBinding(TimeProvider clock,IReplayBusinessScheduler scheduler,string account,int portfolio,int fund,Guid configurationId)
    {
        if (configurationId==Guid.Empty||clock is not IMessageFrameClockIdentity { RunId: { } run } || run == Guid.Empty ||
            !ReferenceEquals(clock,scheduler.BusinessClock) || string.IsNullOrWhiteSpace(account) || portfolio <= 0 || fund <= 0)
            throw new InvalidOperationException("BACKTEST.EXECUTION.BINDING_INVALID");
        Clock=clock; Scheduler=scheduler; RunId=run; ConfigurationId=configurationId; Account=account; Portfolio=portfolio; Fund=fund;
    }

    public void Bind(EsDailyExecutionPlan plan)
    {
        if (Plan is not null || plan.SetId != ConfigurationId || plan.Account != Account || plan.Portfolio != Portfolio ||
            plan.Fund != Fund || !plan.Automatic || plan.ExpectedAssignmentRevision <= 0)
            throw new InvalidOperationException("BACKTEST.EXECUTION.PLAN_MISMATCH");
        Plan=plan;
    }

    /// <summary>Validate a fresh Run against its immutable prepared configuration, without relabeling either persisted identity.</summary>
    public bool CanBindSession(EsDailyExecutionPlan plan,EsDailySessionEntityId session,DateTime now,DateTime open,DateTime flatten)
        =>Plan==plan&&plan.SetId==ConfigurationId&&session.ScopeId==RunId&&
          plan.CanBindSession(session with{ScopeId=ConfigurationId},now,open,flatten);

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
public sealed record EsDailySnapshotReplaySourceBinding(EsDailySessionEntityId Session,Guid JournalEpoch,EsDailyJournalReadLimits Limits)
{
    public void Validate(){ArgumentNullException.ThrowIfNull(Limits);Limits.Validate();if(Session.ScopeId==Guid.Empty||string.IsNullOrWhiteSpace(Session.Contract)||string.IsNullOrWhiteSpace(Session.SourceLineage)||JournalEpoch==Guid.Empty)throw new ArgumentException("BACKTEST.EXECUTION.SNAPSHOT_SOURCE_INVALID");}
    public void Require(EsDailySessionEntityId session,Guid epoch,EsDailyJournalReadLimits limits){Validate();if(Session!=session||JournalEpoch!=epoch||Limits!=limits)throw new InvalidDataException("BACKTEST.EXECUTION.SNAPSHOT_SOURCE_SCOPE_OR_LIMITS_CHANGED");}
}
