using NSubstitute;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;
public sealed class ReplayStageTimingIntegrationTests
{
    static readonly DateTimeOffset Start=new(2026,11,4,14,30,0,TimeSpan.Zero);
    [Fact]
    public async Task Timed_publisher_preserves_exact_durable_batch_context_and_lease_ownership()
    {
        var inner=(IReplayTickAggregationEventPublisher)Substitute.For(new[]{typeof(IReplayTickAggregationEventPublisher),typeof(IDurableTickPublicationBatch),typeof(IRecoveredFuturesItiPublisher),typeof(ITickAggregationPublisherDiagnostics)},Array.Empty<object>());
        var timings=new ReplayStageTimings();timings.Enable();
        var clock=new ReplayTimeProvider(Start,new(Guid.NewGuid(),1));var barrier=new ReplayCausalBarrier(clock.Identity);var registry=new ReplayCausalWorkRegistry(clock,barrier);
        inner.BusinessClock.Returns(clock);inner.JoinsSourceFrame.Returns(true);
        var wrapper=ReplayTimedTickPublisher.Wrap(inner,timings);
        Assert.Same(clock,Assert.IsAssignableFrom<IReplayTickAggregationEventPublisher>(wrapper).BusinessClock);
        Assert.True(((IReplayTickAggregationEventPublisher)wrapper).JoinsSourceFrame);
        Assert.IsAssignableFrom<ITickAggregationPublisherDiagnostics>(wrapper);
        var root=barrier.BeginFrame(clock.Identity,1);var packet=new FuturesTickQuoteDataChangedEvent{QuoteCount=2};var lease=Substitute.For<ITickQuoteBufferLease>();
        IReadOnlyList<IEvent> sources=new IEvent[]{packet};
        var called=false;
        ((IDurableTickPublicationBatch)inner).PublishBatchAsync(sources,true,Arg.Any<CancellationToken>()).Returns(call=>
        {Assert.Same(sources,call[0]);Assert.Equal(root.FrameId,clock.ReplayFrameId);called=true;return ValueTask.CompletedTask;});
        inner.PublishAsync(packet,lease,Arg.Any<CancellationToken>()).Returns(call=>
        {Assert.Same(packet,call[0]);Assert.Same(lease,call[1]);Assert.Equal(root.FrameId,clock.ReplayFrameId);return ValueTask.CompletedTask;});
        using(registry.EnterRoot(root))
        {
            await ((IDurableTickPublicationBatch)wrapper).PublishBatchAsync(sources,true,default);
            await wrapper.PublishAsync(packet,lease,default);
            await ((IRecoveredFuturesItiPublisher)wrapper).PublishRecoveredAsync(new FuturesMarketPriceUpdatedRealtimeEvent(),default);
        }
        Assert.True(called);lease.DidNotReceive().Dispose();
        root.CompleteAfterDurableEffectsRegistered();
        var row=Assert.Single(timings.Snapshot().Stages,x=>x.Name==nameof(ReplayStage.QuotePublication));
        Assert.Equal(1,row.Succeeded);Assert.Equal(2,row.Units);Assert.Equal(0,barrier.OutstandingCount);
        var failure=new IOException("same send failure");inner.PublishAsync(packet,lease,Arg.Any<CancellationToken>()).Returns(_=>ValueTask.FromException(failure));
        Assert.Same(failure,await Assert.ThrowsAsync<IOException>(()=>wrapper.PublishAsync(packet,lease,default).AsTask()));
        Assert.Equal(1,Assert.Single(timings.Snapshot().Stages,x=>x.Name==nameof(ReplayStage.QuotePublication)).Failed);
        lease.DidNotReceive().Dispose();
        var ordinary=Substitute.For<ITickAggregationEventPublisher>();Assert.Same(ordinary,ReplayTimedTickPublisher.Wrap(ordinary,timings));
    }
    [Fact]
    public async Task Actual_joined_publisher_handler_receives_identical_quote_and_disposes_lease_once()
    {
        var timings=new ReplayStageTimings();timings.Enable();var clock=new ReplayTimeProvider(Start,new(Guid.NewGuid(),1));
        var barrier=new ReplayCausalBarrier(clock.Identity);var registry=new ReplayCausalWorkRegistry(clock,barrier);
        var supervisor=Substitute.For<TomasAI.IFM.Shared.EventModelActor.Contracts.IActorSupervisor>();
        var producer=Substitute.For<TomasAI.IFM.Shared.EventModelActor.Contracts.IActorProducer>();
        supervisor.GetProducer(Arg.Any<TomasAI.IFM.Shared.EventModelActor.ActorMailboxId>()).Returns(producer);
        await using var actual=new TomasAI.IFM.Framework.MarketData.TickAggregation.TickAggregationEventPublisher(supervisor,timeProvider:clock,replayBinding:registry);
        var wrapper=ReplayTimedTickPublisher.Wrap(actual,timings);await wrapper.StartAsync();
        var buffer=new FuturesTickQuoteData[1];var lease=Substitute.For<ITickQuoteBufferLease>();lease.Buffer.Returns(buffer);lease.Count.Returns((ushort)1);
        var packet=new FuturesTickQuoteDataChangedEvent{Id=Guid.NewGuid(),CommandId=Guid.NewGuid(),QuoteCount=1,QuoteData=new(buffer,1),
            Subject=new(TomasAI.IFM.Shared.EventModelActor.ActorType.Realtime,FuturesTickQuoteDataChangedEvent.Actor,FuturesTickQuoteDataChangedEvent.Verb,"timed")};
        var root=barrier.BeginFrame(clock.Identity,1);var observed=false;
        producer.SendAsync<FuturesTickQuoteDataChangedEvent,TickDataEntityId>(Arg.Any<TomasAI.IFM.Shared.EventModelActor.ActorSubject>(),packet,Arg.Any<CancellationToken>()).Returns(call=>
        {Assert.Same(packet,call[1]);Assert.Equal(root.FrameId,MessageOrigins.Get(packet)?.ReplayFrameId);observed=true;return ValueTask.CompletedTask;});
        using(registry.EnterRoot(root))await wrapper.PublishAsync(packet,lease,default);
        Assert.True(observed);lease.Received(1).Dispose();root.CompleteAfterDurableEffectsRegistered();
        await wrapper.StopAsync();Assert.Equal(0,barrier.OutstandingCount);
    }
    [Fact]
    public async Task Scheduler_records_failed_owner_without_changing_exception_or_current_frame()
    {
        var timings=new ReplayStageTimings();timings.Enable();var clock=new ReplayTimeProvider(Start,new(Guid.NewGuid(),1));
        var barrier=new ReplayCausalBarrier(clock.Identity);var registry=new ReplayCausalWorkRegistry(clock,barrier);
        using var scheduler=new ReplayBusinessScheduler(clock,barrier,registry,timings);
        var error=new IOException("owner failed");
        using var registration=scheduler.Schedule("actual-owner",TimeSpan.Zero,Timeout.InfiniteTimeSpan,_=>ValueTask.FromException(error));
        var root=barrier.BeginFrame(clock.Identity,1);
        using(registry.EnterRoot(root))Assert.Same(error,await Assert.ThrowsAsync<IOException>(()=>scheduler.DispatchDueAsync(root,default).AsTask()));
        var row=Assert.Single(timings.Snapshot().Owners,x=>x.Name=="actual-owner");Assert.Equal("actual-owner",row.Name);Assert.Equal(1,row.Failed);
        root.CompleteAfterDurableEffectsRegistered();Assert.Equal(0,barrier.OutstandingCount);Assert.Equal(Start,clock.GetUtcNow());
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Coordinator_preserves_input_timer_order_and_original_cancellation(bool cancel)
    {
        var timings=new ReplayStageTimings();timings.Enable();var clock=new ReplayTimeProvider(Start,new(Guid.NewGuid(),1));var barrier=new ReplayCausalBarrier(clock.Identity);
        var dispatcher=new Dispatcher();using var timer=clock.CreateTimer(_=>dispatcher.Events.Add("timer"),null,TimeSpan.Zero,Timeout.InfiniteTimeSpan);
        using var cancellation=new CancellationTokenSource();if(cancel)cancellation.Cancel();
        var coordinator=new ReplayCoordinator<int>(clock.Identity,clock,barrier,dispatcher,TimeSpan.FromSeconds(2),stageTimings:timings);
        if(cancel)await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>coordinator.RunAsync(Rows(),Start.AddSeconds(1),cancellation.Token));
        else
        {
            var output=await coordinator.RunAsync(Rows(),Start.AddSeconds(1),default);
            Assert.Equal(new[]{"raw","timer"},dispatcher.Events);Assert.Equal(1,output.InputFrames);Assert.Equal(1,output.TimerFrames);
            Assert.Equal(2,Assert.Single(timings.Snapshot().Stages,x=>x.Name==nameof(ReplayStage.SourceRead)).Count);
            Assert.Equal(1,Assert.Single(timings.Snapshot().Stages,x=>x.Name==nameof(ReplayStage.RawDispatch)).Succeeded);
        }
        Assert.Equal(0,timings.Snapshot().ActiveScopes);
    }
    static async IAsyncEnumerable<ReplayScheduledInput<int>> Rows()
    {yield return new((Start.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100,1,1,"source",1,ReplayInputPriority.MarketData,7);await Task.CompletedTask;}
    sealed class Dispatcher:IReplayFrameDispatcher<int>
    {
        internal readonly List<string> Events=[];
        public ValueTask AcknowledgeNativeClockAsync(ReplayGeneration generation,DateTimeOffset instant,CancellationToken token){token.ThrowIfCancellationRequested();return ValueTask.CompletedTask;}
        public ValueTask DispatchInputAsync(ReplayScheduledInput<int> input,ReplayCausalBarrier.Work frame,CancellationToken token){Events.Add("raw");return ValueTask.CompletedTask;}
        public ValueTask DispatchDueTimersAsync(ReplayTimeProvider clock,ReplayCausalBarrier.Work frame,CancellationToken token){clock.DispatchDueTimers();return ValueTask.CompletedTask;}
    }
}
