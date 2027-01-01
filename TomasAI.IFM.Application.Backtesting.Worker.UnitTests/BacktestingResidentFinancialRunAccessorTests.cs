using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;
using TomasAI.IFM.Domain.Trade.Order.Broker.Realtime;
using TomasAI.IFM.Domain.BrokerAccount.Realtime;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

// Context ownership/adaptation only. No actor start, grant, submission or financial writes.
public sealed class BacktestingResidentFinancialRunAccessorTests
{
    static readonly DateTimeOffset At = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    sealed record Run(ResidentReplayRunContext Context, BacktestingResidentFinancialRunState State);

    [Fact]
    public void Same_accessor_selects_fresh_paper_scheduler_emulator_and_execution_state()
    {
        var router = new ResidentReplayRunRouter(); var accessor = new BacktestingResidentFinancialRunAccessor(router);
        var paper = (IEsDailyPaperRunContextAccessor)accessor; var actor = (IEsDailyExecutionActorRunBinding)accessor;
        var first = Register(router); var second = Register(router); var dataA = Data(first); var dataB = Data(second);
        using (router.EnterRun(first.Context))
        {
            Assert.Same(first.State, accessor.RequireCurrent()); Assert.Same(first.State.Paper, paper.RequireCurrent());
            Assert.Throws<InvalidOperationException>(() => actor.RequireCurrent());
            actor.BindCurrent(dataA); Assert.Same(dataA, actor.RequireCurrent());
        }
        using (router.EnterRun(second.Context))
        {
            Assert.Same(second.State.Paper, paper.RequireCurrent()); Assert.Null(second.State.ActorRunState);
            Assert.NotSame(first.State.Emulator.Ledger, accessor.RequireCurrent().Emulator.Ledger);
            Assert.NotSame(first.State.Scheduler, accessor.RequireCurrent().Scheduler);
            actor.BindCurrent(dataB); Assert.Same(dataB, actor.RequireCurrent()); actor.ReleaseCurrent(dataB);
        }
        using (router.EnterRun(first.Context)) { Assert.Same(dataA, actor.RequireCurrent()); actor.ReleaseCurrent(dataA); }
        Dispose(router, first); Dispose(router, second);
    }

    [Fact]
    public void Missing_run_never_falls_back_to_last_selected_paper_or_actor_state()
    {
        var router = new ResidentReplayRunRouter(); var accessor = new BacktestingResidentFinancialRunAccessor(router);
        var run = Register(router);
        using (router.EnterRun(run.Context)) Assert.Same(run.State, accessor.RequireCurrent());
        Assert.Throws<InvalidOperationException>(() => accessor.RequireCurrent());
        Assert.Throws<InvalidOperationException>(() => ((IEsDailyPaperRunContextAccessor)accessor).CaptureCurrent());
        Assert.Throws<InvalidOperationException>(() => ((IEsDailyExecutionActorRunAccessor)accessor).RequireCurrent());
        Dispose(router, run);
    }

    [Fact]
    public void Actor_slot_is_bound_once_and_release_requires_the_exact_original_state()
    {
        var router = new ResidentReplayRunRouter(); var accessor = new BacktestingResidentFinancialRunAccessor(router);
        var actor = (IEsDailyExecutionActorRunBinding)accessor; var run = Register(router);
        var actual = Data(run); var other = Data(run);
        using (router.EnterRun(run.Context))
        {
            actor.BindCurrent(actual);
            Assert.Throws<InvalidOperationException>(() => actor.BindCurrent(other));
            Assert.Throws<InvalidOperationException>(() => actor.ReleaseCurrent(other));
            Assert.Same(actual, actor.RequireCurrent()); actor.ReleaseCurrent(actual);
            Assert.Null(run.State.ActorRunState);
            Assert.Throws<InvalidOperationException>(() => actor.RequireCurrent());
            Assert.Throws<InvalidOperationException>(() => actor.BindCurrent(actual));
            Assert.Throws<InvalidOperationException>(() => actor.BindCurrent(other));
            Assert.Throws<InvalidOperationException>(() => actor.ReleaseCurrent(actual));
        }
        Dispose(router, run);
    }

    [Fact]
    public void Wrong_actor_clock_or_broker_account_is_rejected_before_slot_is_consumed()
    {
        var router = new ResidentReplayRunRouter(); var accessor = new BacktestingResidentFinancialRunAccessor(router);
        var actor = (IEsDailyExecutionActorRunBinding)accessor; var run = Register(router);
        var sameIdentityDifferentClock = new ReplayTimeProvider(At, run.Context.Clock.Identity);
        var otherBroker = Substitute.For<ITradeBroker>(); otherBroker.AccountAlias.Returns("OTHER"); otherBroker.Environment.Returns(BrokerEnvironment.Emulator);
        using (router.EnterRun(run.Context))
        {
            Assert.Throws<InvalidDataException>(() => actor.BindCurrent(Data(run, clock: sameIdentityDifferentClock)));
            Assert.Throws<InvalidDataException>(() => actor.BindCurrent(Data(run, broker: otherBroker)));
            Assert.Null(run.State.ActorRunState);
            var actual = Data(run); actor.BindCurrent(actual); actor.ReleaseCurrent(actual);
        }
        Dispose(router, run);
    }

    [Fact]
    public void Paper_and_actor_callback_leases_keep_the_original_run_after_selection_changes()
    {
        var router = new ResidentReplayRunRouter(); var accessor = new BacktestingResidentFinancialRunAccessor(router);
        var paper = (IEsDailyPaperRunContextAccessor)accessor; var actor = (IEsDailyExecutionActorRunBinding)accessor;
        var first = Register(router); var second = Register(router); var data = Data(first);
        IEsDailyPaperRunContextLease paperLease; IEsDailyExecutionActorRunLease actorLease;
        using (router.EnterRun(first.Context))
        {
            actor.BindCurrent(data); paperLease = paper.CaptureCurrent(); actorLease = actor.CaptureCurrent();
        }
        Assert.Same(first.State.Paper, paperLease.Context);
        Assert.Throws<InvalidOperationException>(() => router.Release(first.Context));
        using (router.EnterRun(second.Context))
        {
            using (paperLease.Enter()) Assert.Same(first.State.Paper, paper.RequireCurrent());
            using (actorLease.Enter()) Assert.Same(data, actor.RequireCurrent());
            Assert.Same(second.State, accessor.RequireCurrent());
        }
        paperLease.Dispose(); actorLease.Dispose();
        Assert.Throws<ObjectDisposedException>(() => paperLease.Context);
        Assert.Throws<ObjectDisposedException>(() => actorLease.Enter());
        using (router.EnterRun(first.Context)) actor.ReleaseCurrent(data);
        Dispose(router, first); Dispose(router, second);
    }

    [Fact]
    public void Composite_cannot_be_selected_under_another_run_clock()
    {
        var router = new ResidentReplayRunRouter(); var accessor = new BacktestingResidentFinancialRunAccessor(router);
        var first = Register(router); var clock = new ReplayTimeProvider(At, new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(clock.Identity);
        var invalid = router.Register(clock, barrier, new(clock, barrier), first.State);
        using (router.EnterRun(invalid)) Assert.Throws<InvalidDataException>(() => accessor.RequireCurrent());
        router.Release(invalid); Dispose(router, first);
    }

    [Fact]
    public void Composite_requires_paper_and_scheduler_to_have_the_same_actual_owner()
    {
        var router = new ResidentReplayRunRouter(); var run = Register(router);
        using var wrong = new ReplayBusinessScheduler(run.Context.Clock, run.Context.Barrier, run.Context.Work);
        Assert.Throws<InvalidDataException>(() => new BacktestingResidentFinancialRunState(wrong, run.State.Paper, run.State.Emulator));
        Dispose(router, run);
    }

    [Fact]
    public void Equal_run_identity_cannot_substitute_another_concrete_emulator_clock()
    {
        var router = new ResidentReplayRunRouter(); var accessor = new BacktestingResidentFinancialRunAccessor(router);
        var clock = new ReplayTimeProvider(At, new(Guid.NewGuid(), 1)); var barrier = new ReplayCausalBarrier(clock.Identity);
        var work = new ReplayCausalWorkRegistry(clock, barrier); using var scheduler = new ReplayBusinessScheduler(clock, barrier, work);
        var otherClock = new ReplayTimeProvider(At, clock.Identity); var emulatorClock = new BacktestingEmulatorClock(otherClock);
        var ledger = new EmulatorLedger(emulatorClock.CreateScenario("PAPER", 100000m, 1m, TimeSpan.FromSeconds(2)), emulatorClock, new InMemoryEmulatorLedgerStore());
        var broker = new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger), new EmulatedBrokerAccount(ledger), timeProvider: otherClock);
        var paper = new EsDailyPaperOwner.RunContext(Substitute.For<IServiceProvider>(), broker, new(), new(clock, scheduler, "PAPER", 1, 1, Guid.NewGuid()));
        var state = new BacktestingResidentFinancialRunState(scheduler, paper, new(emulatorClock, ledger, broker));
        var context = router.Register(clock, barrier, work, state);
        using (router.EnterRun(context)) Assert.Throws<InvalidOperationException>(() => accessor.RequireCurrent());
        router.Release(context);
    }

    [Fact]
    public void Order_and_account_readers_capture_original_run_state_without_starting_subscriptions()
    {
        var router = new ResidentReplayRunRouter(); var accessor = new BacktestingResidentFinancialRunAccessor(router);
        var orders = (IBrokerOrderObservationRunAccessor)accessor; var accounts = (IBrokerAccountObservationRunAccessor)accessor;
        var first = Register(router); var second = Register(router);
        IBrokerOrderObservationRunLease orderLease; IBrokerAccountObservationRunLease accountLease;
        using (router.EnterRun(first.Context))
        {
            Assert.Equal(first.Context.RunId, orders.RequireCurrent().RunId);
            Assert.Same(first.State.Paper.Broker, orders.RequireCurrent().Broker);
            orderLease = orders.CaptureCurrent(); accountLease = accounts.CaptureCurrent();
        }
        using (router.EnterRun(second.Context))
        {
            Assert.NotSame(first.State.BrokerOrders, orders.RequireCurrent());
            Assert.NotSame(first.State.BrokerAccount, accounts.RequireCurrent());
            Assert.Same(first.State.BrokerOrders, orderLease.State);
            Assert.Same(first.State.BrokerAccount, accountLease.State);
            using (orderLease.Enter()) Assert.Same(first.State.BrokerOrders, orders.RequireCurrent());
            using (accountLease.Enter()) Assert.Same(first.State.BrokerAccount, accounts.RequireCurrent());
            Assert.Same(second.State, accessor.RequireCurrent());
        }
        Assert.Throws<InvalidOperationException>(() => router.Release(first.Context));
        orderLease.Dispose(); accountLease.Dispose();
        Dispose(router, first); Dispose(router, second);
    }

    static Run Register(ResidentReplayRunRouter router)
    {
        var clock = new ReplayTimeProvider(At, new(Guid.NewGuid(), 1)); var barrier = new ReplayCausalBarrier(clock.Identity);
        var work = new ReplayCausalWorkRegistry(clock, barrier); var scheduler = new ReplayBusinessScheduler(clock, barrier, work);
        var emulatorClock = new BacktestingEmulatorClock(clock);
        var ledger = new EmulatorLedger(emulatorClock.CreateScenario("PAPER", 100000m, 1m, TimeSpan.FromSeconds(2)), emulatorClock, new InMemoryEmulatorLedgerStore());
        var broker = new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger), new EmulatedBrokerAccount(ledger), timeProvider: clock);
        var emulator = new BacktestingResidentEmulatorState(emulatorClock, ledger, broker);
        var replay = new EsDailyReplayExecutionBinding(clock, scheduler, "PAPER", 1, 1, Guid.NewGuid());
        var paper = new EsDailyPaperOwner.RunContext(Substitute.For<IServiceProvider>(), broker, new(), replay);
        var state = new BacktestingResidentFinancialRunState(scheduler, paper, emulator);
        return new(router.Register(clock, barrier, work, state), state);
    }
    static EsDailyExecutionActorRunState Data(Run run, TimeProvider? clock = null, ITradeBroker? broker = null)
    {
        broker ??= run.State.Paper.Broker;
        var options = new EsDailyExecutionRuntimeOptions(true, "Emulator/" + Uri.EscapeDataString(broker.AccountAlias) + "/ES/Daily", TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(1));
        return new(broker, Substitute.For<ICachedSequenceIdPool>(), Substitute.For<ICachedSequenceIdPool>(), Substitute.For<ICachedSequenceIdPool>(),
            new EsDailyExecutionSourceBuffer(4), options, new EsDailyExecutionHostPermit(), Substitute.For<IEsDailyPortfolioRiskEvaluator>(), clock ?? run.Context.Clock);
    }
    static void Dispose(ResidentReplayRunRouter router, Run run) { run.State.Scheduler.Dispose(); router.Release(run.Context); }
}
