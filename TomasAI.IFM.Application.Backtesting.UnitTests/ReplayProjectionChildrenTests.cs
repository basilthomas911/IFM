using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayProjectionChildrenTests
{
    static readonly DateTimeOffset At=new(2026,11,4,14,30,0,TimeSpan.Zero);
    [Fact]
    public async Task ExactRootWaitsForTheWholeTransferredDescendantChainWithoutCompletingItself()
    {
        var id=new ReplayGeneration(Guid.NewGuid(),1);var barrier=new ReplayCausalBarrier(id);
        var root=barrier.BeginFrame(id,1);var child=root.RegisterChild(id);
        var waiting=barrier.WaitForChildrenAsync(root,default);
        for(var n=0;n<1000;n++)
        {
            var descendant=child.RegisterChild(id);child.CompleteAfterDurableEffectsRegistered();child=descendant;
            Assert.False(waiting.IsCompleted);
        }
        child.CompleteAfterDurableEffectsRegistered();await waiting.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(1,barrier.OutstandingCount);root.RequireActive(id);
        root.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(default);
    }
    [Fact]
    public async Task ForeignChildAndCompletedRootsCannotClaimAProjectionBoundary()
    {
        var id=new ReplayGeneration(Guid.NewGuid(),1);var barrier=new ReplayCausalBarrier(id);var root=barrier.BeginFrame(id,1);
        var child=root.RegisterChild(id);var other=new ReplayCausalBarrier(id).BeginFrame(id,1);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>barrier.WaitForChildrenAsync(other,default));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>barrier.WaitForChildrenAsync(child,default));
        child.CompleteAfterDurableEffectsRegistered();root.CompleteAfterDurableEffectsRegistered();
        await Assert.ThrowsAsync<InvalidOperationException>(()=>barrier.WaitForChildrenAsync(root,default));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedDescendantCannotBeWaivedByFenceOrPhysicalCancellation(bool fence)
    {
        var id=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(At,id);var barrier=new ReplayCausalBarrier(id);
        var root=barrier.BeginFrame(id,1);_=root.RegisterChild(id);using var stopping=new CancellationTokenSource();
        var waiting=barrier.WaitForChildrenAsync(root,stopping.Token);Assert.False(waiting.IsCompleted);
        if(fence){barrier.Fence();await Assert.ThrowsAsync<InvalidOperationException>(()=>waiting.WaitAsync(TimeSpan.FromSeconds(3)));}
        else{stopping.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>waiting.WaitAsync(TimeSpan.FromSeconds(3)));}
        Assert.Equal(2,barrier.OutstandingCount);Assert.Equal(At,clock.GetUtcNow());
    }
    [Fact]
    public void OrdinaryDefaultFramesDoNotAllocateAnOptionalBoundaryNotification()
    {
        var id=new ReplayGeneration(Guid.NewGuid(),1);var barrier=new ReplayCausalBarrier(id);
        for(var n=1;n<=1000;n++){var root=barrier.BeginFrame(id,n);var child=root.RegisterChild(id);child.CompleteAfterDurableEffectsRegistered();root.CompleteAfterDurableEffectsRegistered();}
        Assert.Null(typeof(ReplayCausalBarrier).GetField("changed",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(barrier));
    }
    [Fact]
    public async Task QuoteOnlyActualBrokerFillAndAccountFactsDrainWithoutAFutureTradeOutput()
    {
        var id=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(At,id);var barrier=new ReplayCausalBarrier(id);
        var registry=new ReplayCausalWorkRegistry(clock,barrier);registry.RequireFrames();var brokerClock=new BacktestingEmulatorClock(clock);
        using var observations=new BacktestingBrokerObservationContext(clock,registry,"BACKTEST");
        var store=new InMemoryEmulatorLedgerStore();var ledger=new EmulatorLedger(brokerClock.CreateScenario("BACKTEST",50000,1,TimeSpan.FromSeconds(2),EmulatorFuturesCashPolicies.IntradayEsVariationMargin,25000),brokerClock,store,observations);
        var confirmed=new HashSet<Guid>();
        var opening=barrier.BeginFrame(id,1);
        using(registry.EnterRoot(opening))ledger.Place(new("BACKTEST","quote-only",Guid.NewGuid(),Guid.NewGuid(),FrameworkOrderShape.FuturesOutright,false,
            [new(Guid.NewGuid(),"ES20261218",1,null,null,null,50)],7401,7300,7500,.25m,At.UtcDateTime.AddMinutes(10),"controlled quote-only approval","contract",1000,1000));
        CompleteOrders();var before=ledger.Snapshot();observations.ConfirmAccountSnapshotPublished(before.Generation,before.SourceSequence);
        opening.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(default);
        clock.AdvanceClockTo(At.AddSeconds(1));var quote=barrier.BeginFrame(id,2);
        using(registry.EnterRoot(quote))Assert.Equal(1,ledger.PublishBacktestingQuote(brokerClock,new("ES20261218",7400,7400.25m,10,10,
            clock.GetUtcNow().UtcDateTime,1,2,brokerClock.IsolationScope+"/Databento/GLBX.MDP3/controlled-quote-only")));
        Assert.Single(ledger.Snapshot().Positions);
        var wait=barrier.WaitForChildrenAsync(quote,default);Assert.False(wait.IsCompleted);
        CompleteOrders();Assert.False(wait.IsCompleted);var head=ledger.Snapshot();
        using(observations.EnterAccountSnapshot(head.Generation,head.SourceSequence))Assert.Equal(quote.FrameId,clock.ReplayFrameId);
        observations.ConfirmAccountSnapshotPublished(head.Generation,head.SourceSequence);
        await wait.WaitAsync(TimeSpan.FromSeconds(3));Assert.Equal(1,barrier.OutstandingCount);
        Assert.Equal(At.AddSeconds(1),clock.GetUtcNow());quote.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(default);
        void CompleteOrders()
        {
            foreach(var fact in store.Load()!.Observations.Where(value=>value.Kind!=FrameworkObservationKind.AccountSnapshot))
                if(confirmed.Add(fact.ObservationId))observations.ConfirmOrderPublished(fact.ObservationId);
        }
    }
}
