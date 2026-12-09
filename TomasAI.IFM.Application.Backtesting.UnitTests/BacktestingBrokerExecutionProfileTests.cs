using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

/// <summary>Explicit controlled execution mechanics; no historical strategy
/// signal, broker-equivalent fees or production-order acceptance is claimed.</summary>
public sealed class BacktestingBrokerExecutionProfileTests
{
    static readonly DateTimeOffset At=new(2026,11,4,14,30,0,TimeSpan.Zero);
    static FrameworkOrderRequest Order(BacktestingEmulatorClock clock,string id,int direction=1,bool close=false,decimal limit=7401)
        => new("BACKTEST",id,Guid.NewGuid(),Guid.NewGuid(),FrameworkOrderShape.FuturesOutright,close,
            [new(Guid.NewGuid(),"ES20261218",direction,null,null,null,50)],direction*limit,
            direction>0?7300:-7500,direction>0?7500:-7300,.25m,clock.UtcNow.AddMinutes(10),"explicit controlled approval","contract",1000,1000);
    static EmulatorQuote Quote(BacktestingEmulatorClock clock,long sequence,decimal bid=7400,decimal ask=7400.25m)
        => new("ES20261218",bid,ask,10,10,clock.UtcNow,1,sequence,clock.IsolationScope+"/Databento/GLBX.MDP3/controlled-execution");
    static (ReplayTimeProvider Time,BacktestingEmulatorClock Clock,EmulatorScenario Scenario) Setup(int ticks,TimeSpan latency)
    {
        var time=new ReplayTimeProvider(At,new(Guid.NewGuid(),1));var clock=new BacktestingEmulatorClock(time);
        return(time,clock,clock.CreateScenario("BACKTEST",50000,1,TimeSpan.FromSeconds(2),
            EmulatorFuturesCashPolicies.IntradayEsVariationMargin,25000,ticks,latency));
    }
    static IDisposable Frame(ReplayTimeProvider time) => time.EnterReplayFrame(time.Identity.RunId,time.WorkerGenerationId,Guid.NewGuid());
    [Fact]
    public void Zero_profile_preserves_exact_decimal_fill_bytes_and_omits_new_checkpoint_fields()
    {
        var f=Setup(0,TimeSpan.Zero);var store=new InMemoryEmulatorLedgerStore();var ledger=new EmulatorLedger(f.Scenario,f.Clock,store);
        var quote=Quote(f.Clock,1,7400m,7401m);ledger.Place(Order(f.Clock,"open",limit:7401));
        Assert.Equal(1,ledger.PublishBacktestingQuote(f.Clock,quote));
        var fill=Assert.Single(store.Load()!.Observations,x=>x.Kind==FrameworkObservationKind.Execution);
        Assert.Equal(decimal.GetBits(quote.Ask),decimal.GetBits(fill.Price));
        var json=System.Text.Json.JsonSerializer.Serialize(store.Load());
        Assert.DoesNotContain("ReplaySlippageTicks",json);Assert.DoesNotContain("ReplayBrokerResponseLatencyTicks",json);
        Assert.DoesNotContain("PendingReplayOperations",json);
    }
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Adverse_tick_slippage_is_in_actual_fills_cash_and_pnl_and_never_overrides_a_limit(int direction)
    {
        var f=Setup(1,TimeSpan.Zero);var store=new InMemoryEmulatorLedgerStore();var ledger=new EmulatorLedger(f.Scenario,f.Clock,store);
        var entry=Order(f.Clock,"open",direction,limit:direction>0?7400.25m:7400);
        ledger.Place(entry);Assert.Equal(0,ledger.PublishBacktestingQuote(f.Clock,Quote(f.Clock,1)));
        Assert.Empty(ledger.Snapshot().Positions);
        ledger.Modify(new("BACKTEST","open",Guid.NewGuid(),direction>0?7400.50m:-7399.75m,1));
        Assert.Equal(1,ledger.PublishBacktestingQuote(f.Clock,Quote(f.Clock,2)));
        var openFill=Assert.Single(store.Load()!.Observations,x=>x.Kind==FrameworkObservationKind.Execution);
        Assert.Equal(direction>0?7400.50m:7399.75m,openFill.Price);
        Assert.Equal(49999,ledger.Snapshot().CashBalance);Assert.Equal(24999,ledger.Snapshot().AvailableFunds);
        ledger.Place(Order(f.Clock,"close",-direction,true,limit:direction>0?7401:7398.75m));
        Assert.Equal(1,ledger.PublishBacktestingQuote(f.Clock,direction>0?Quote(f.Clock,3,7401.75m,7402):Quote(f.Clock,3,7398.25m,7398.5m)));
        var fills=store.Load()!.Observations.Where(x=>x.Kind==FrameworkObservationKind.Execution).ToArray();
        Assert.Equal(2,fills.Length);Assert.Equal(direction>0?7401.50m:7398.75m,fills[1].Price);
        Assert.Empty(ledger.Snapshot().Positions);Assert.Equal(50048,ledger.Snapshot().CashBalance);
        Assert.Equal(ledger.Snapshot().CashBalance,ledger.Snapshot().AvailableFunds);
        Assert.Throws<InvalidDataException>(()=>new EmulatorLedger(f.Scenario with { ReplaySlippageTicks=0 },f.Clock,store));
    }
    [Fact]
    public void Latency_yields_origin_frame_then_due_frame_waits_for_actual_broker_and_account_work()
    {
        var f=Setup(1,TimeSpan.FromSeconds(1));var barrier=new ReplayCausalBarrier(f.Time.Identity);
        var work=new ReplayCausalWorkRegistry(f.Time,barrier,100);work.RequireFrames();
        using var context=new BacktestingBrokerObservationContext(f.Time,work,"BACKTEST");
        var store=new InMemoryEmulatorLedgerStore();var ledger=new EmulatorLedger(f.Scenario,f.Clock,store,context);
        var root=barrier.BeginFrame(f.Time.Identity,1);FrameworkOrderRequest request;FrameworkDispatchReceipt receipt;
        using(work.EnterRoot(root))
        {
            ledger.PublishBacktestingQuote(f.Clock,Quote(f.Clock,1));request=Order(f.Clock,"open",limit:7400.5m);
            receipt=ledger.Place(request);Assert.Equal(receipt,ledger.Place(request));
            Assert.Empty(store.Load()!.Observations);Assert.Single(store.Load()!.PendingReplayOperations!);
        }
        root.CompleteAfterDurableEffectsRegistered();Assert.Equal(0,barrier.OutstandingCount);
        Assert.Equal(At.AddSeconds(1),f.Time.NextTimerUtc);Assert.Empty(ledger.Snapshot().Positions);
        f.Time.AdvanceClockTo(At.AddSeconds(1));var due=barrier.BeginFrame(f.Time.Identity,2);
        using(work.EnterRoot(due))f.Time.DispatchDueTimers();
        due.CompleteAfterDurableEffectsRegistered();Assert.True(barrier.OutstandingCount>0);
        Assert.Null(store.Load()!.PendingReplayOperations);Assert.Single(ledger.Snapshot().Positions);
        Assert.Equal(receipt,ledger.Place(request));
        var head=ledger.Snapshot();
        foreach(var fact in store.Load()!.Observations.Where(x=>x.Kind!=FrameworkObservationKind.AccountSnapshot))
        {
            Assert.Equal(At.AddSeconds(1).UtcDateTime,fact.OccurredAtUtc);
            using(context.EnterOrder(fact.ObservationId))Assert.Equal(due.FrameId,f.Time.ReplayFrameId);
            context.ConfirmOrderPublished(fact.ObservationId);
        }
        Assert.True(barrier.OutstandingCount>0);
        using(context.EnterAccountSnapshot(head.Generation,head.SourceSequence))Assert.Equal(due.FrameId,f.Time.ReplayFrameId);
        context.ConfirmAccountSnapshotPublished(head.Generation,head.SourceSequence);Assert.Equal(0,barrier.OutstandingCount);
    }
    [Fact]
    public void Delayed_arrival_uses_current_book_and_rejects_stale_withdrawn_or_expired_evidence()
    {
        foreach(var mode in new[]{"stale","withdrawn","expired"})
        {
            var f=Setup(0,TimeSpan.FromSeconds(3));var store=new InMemoryEmulatorLedgerStore();var ledger=new EmulatorLedger(f.Scenario,f.Clock,store);
            using(Frame(f.Time))
            {
                ledger.PublishBacktestingQuote(f.Clock,Quote(f.Clock,1));var request=Order(f.Clock,"open");
                if(mode=="expired")request=request with { ValidUntilUtc=f.Clock.UtcNow.AddSeconds(1) };
                ledger.Place(request);
                if(mode=="withdrawn")ledger.WithdrawBacktestingQuote(f.Clock,"ES20261218",f.Clock.UtcNow,1,2,Quote(f.Clock,2).MarketDataSource);
            }
            f.Time.AdvanceClockTo(At.AddSeconds(3));using(Frame(f.Time))f.Time.DispatchDueTimers();
            Assert.Empty(ledger.Snapshot().Positions);Assert.Equal(50000,ledger.Snapshot().CashBalance);
            Assert.DoesNotContain(store.Load()!.Observations,x=>x.Kind==FrameworkObservationKind.Execution);
            if(mode=="expired")Assert.Contains(store.Load()!.Observations,x=>x.Kind==FrameworkObservationKind.Rejected&&x.Category=="EM.EXPIRED");
        }
    }
    [Fact]
    public void Cancel_and_price_change_take_effect_only_at_due_time_and_pending_dispatch_cannot_resume_a_run()
    {
        var f=Setup(0,TimeSpan.FromSeconds(1));var store=new InMemoryEmulatorLedgerStore();var ledger=new EmulatorLedger(f.Scenario,f.Clock,store);
        using(Frame(f.Time)){ledger.PublishBacktestingQuote(f.Clock,Quote(f.Clock,1));ledger.Place(Order(f.Clock,"open",limit:7399));}
        Assert.Throws<InvalidDataException>(()=>new EmulatorLedger(f.Scenario,f.Clock,store));
        f.Time.AdvanceClockTo(At.AddSeconds(1));using(Frame(f.Time))f.Time.DispatchDueTimers();
        using(Frame(f.Time))ledger.Modify(new("BACKTEST","open",Guid.NewGuid(),7401,1));
        Assert.Empty(ledger.Snapshot().Positions);
        f.Time.AdvanceClockTo(At.AddSeconds(2));using(Frame(f.Time))f.Time.DispatchDueTimers();
        Assert.Single(ledger.Snapshot().Positions); // Changed limit matched the current still-fresh book, not a fabricated quote.
        using(Frame(f.Time)){ledger.Place(Order(f.Clock,"close",-1,true,limit:7410));ledger.Cancel(new("BACKTEST","close",Guid.NewGuid(),1));}
        f.Time.AdvanceClockTo(At.AddSeconds(3));using(Frame(f.Time))f.Time.DispatchDueTimers();
        Assert.Contains(store.Load()!.Observations,x=>x.Kind==FrameworkObservationKind.Cancelled&&x.BrokerOrderId=="close");
        Assert.Single(ledger.Snapshot().Positions);Assert.Null(store.Load()!.PendingReplayOperations);
        Assert.Throws<ArgumentException>(()=>new EmulatorLedger(f.Scenario,new SystemEmulatorClock()));
    }
}

