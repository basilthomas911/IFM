using NSubstitute;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Publication;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Framework.MarketData.DataBento.TickAggregation.Contracts;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed partial class NativeReplayFrameDispatcherTests
{
    [NativeFact]
    public async Task ReservedQuoteProjectionPreservesEveryRawRowAndTradeIdButUsesCurrentFlushOrigin()
    {
        var baseline=await ProjectQuotes(false);
        var candidate=await ProjectQuotes(true);
        Assert.Equal(baseline.Quotes,candidate.Quotes);
        Assert.Equal(baseline.Trades,candidate.Trades);
        Assert.Equal(baseline.InlineQuotes,candidate.InlineQuotes);
        Assert.Equal(4,baseline.Batches.Count);
        Assert.Equal(2,candidate.Batches.Count);
        Assert.Equal(new[]{3,1},candidate.Batches.Select(x=>x.Count));
        Assert.Equal(Start.AddSeconds(3).UtcDateTime,candidate.Batches[0].At);
        Assert.Equal(Start.AddSeconds(4).UtcDateTime,candidate.Batches[1].At);
        Assert.All(candidate.Batches,batch=>Assert.NotNull(batch.Origin.ReplayFrameId));
        Assert.Equal(candidate.TerminalFrame,candidate.Batches[^1].Origin.ReplayFrameId);
    }

    sealed record QuoteBatch(int Count,DateTime At,MessageOrigin Origin);
    sealed record ProjectionResult(FuturesTickQuoteData[] Quotes,TickDataId[] Trades,
        FuturesTickQuoteData[] InlineQuotes,List<QuoteBatch> Batches,Guid TerminalFrame);

    [NativeFact]
    public async Task IneligibleLedgerUsesImmediateProjectionAndTimerFlushPrecedesBusinessCallback()
    {
        var baseline=await ProjectQuotes(false);
        var immediate=await ProjectQuotes(true,_=>false);
        Assert.Equal(baseline.Quotes,immediate.Quotes);Assert.Equal(baseline.Trades,immediate.Trades);
        Assert.Equal(4,immediate.Batches.Count);
        var timer=await ProjectQuotes(true,null,true);
        Assert.Equal(baseline.Quotes,timer.Quotes);Assert.Equal(baseline.Trades,timer.Trades);
        Assert.Equal(new[]{2,1,1},timer.Batches.Select(x=>x.Count));
    }

        [NativeFact]
    public async Task UndefinedCrossedAndSizeChangedQuotesAndCapacityBoundariesPreserveRawEvidence()
    {
        var baseline=await ProjectQuotes(false,null,false,true);
        var candidate=await ProjectQuotes(true,null,false,true,2);
        Assert.Equal(baseline.Quotes,candidate.Quotes);Assert.Equal(baseline.Trades,candidate.Trades);
        Assert.Equal(baseline.InlineQuotes,candidate.InlineQuotes);
        Assert.Equal(new[]{2,1,1},candidate.Batches.Select(x=>x.Count));
        Assert.Equal(0u,candidate.Quotes[0].BidSize);
    }

    [NativeFact]
    public async Task RealNativeTradeWaitsForActualQuoteProjectionDescendantsInsideItsUnchangedFrame()
    {
        var identity=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(Start,identity);
        var barrier=new ReplayCausalBarrier(identity);var registry=new ReplayCausalWorkRegistry(clock,barrier);registry.RequireFrames();
        using var native=Native(clock);var publisher=Substitute.For<ITickAggregationEventPublisher>();publisher.IsRunning.Returns(true);
        var entered=new TaskCompletionSource<ReplayCausalBarrier.Work>(TaskCreationOptions.RunContinuationsAsynchronously);
        ReplayCausalBarrier.Work? current=null;var trades=0;
        publisher.PublishAsync(Arg.Any<FuturesTickQuoteDataChangedEvent>(),Arg.Any<ITickQuoteBufferLease>(),Arg.Any<CancellationToken>())
            .Returns(call=>
            {
                Assert.Equal(2,call.Arg<FuturesTickQuoteDataChangedEvent>().QuoteData.Count);
                entered.SetResult(current!.RegisterChild(identity));
                call.Arg<ITickQuoteBufferLease>().Dispose();return ValueTask.CompletedTask;
            });
        publisher.PublishAsync(Arg.Any<FuturesMarketPriceUpdatedRealtimeEvent>(),Arg.Any<CancellationToken>())
            .Returns(call=>{if(call.Arg<FuturesMarketPriceUpdatedRealtimeEvent>().SourceTrade is not null)trades++;return ValueTask.CompletedTask;});
        var router=new TickLiveRouter(Substitute.For<ITickLiveEventPublisher>());router.Activate("ES20261218");
        using var pool=new TickQuoteBufferPool([(8,2)]);
        using var sink=new ReplayFuturesPublicationSink(clock,barrier,new(2026,11,4),
            new("GLBX.MDP3",new(2026,11,4),1,42,"ES20261218",AssetTypeId.Futures),publisher,pool,router,()=>true,new(()=>true),8);
        var dispatch=new NativeReplayFrameDispatcher(clock,barrier,native,sink,new Dictionary<string,uint>{{"es",1}},(_,_,_)=>ValueTask.CompletedTask,registry);
        var first=Row(1);var raw=first.Payload;raw.Presence=1;raw.Price=0;raw.TradeSize=0;raw.Action=raw.Side=0;
        await Drive(first with{Payload=raw});
        var replay=Drive(Row(2));var child=await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var unchanged=current!.FrameId;Assert.False(replay.IsCompleted);Assert.Equal(0,trades);
        var descendant=child.RegisterChild(identity);child.CompleteAfterDurableEffectsRegistered();
        Assert.False(replay.IsCompleted);descendant.CompleteAfterDurableEffectsRegistered();await replay.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(unchanged,current.FrameId);Assert.Equal(1,trades);Assert.Equal(Start.AddSeconds(2),clock.GetUtcNow());
        async Task Drive(ReplayScheduledInput<TomasAI.IFM.Application.MarketData.Rust.Replay.ReplayMarketFrame> row)
        {
            clock.AdvanceClockTo(ReplayInputMerge.ClockInstant(row.AvailabilityNs));
            await dispatch.AcknowledgeNativeClockAsync(identity,clock.GetUtcNow(),default);
            current=barrier.BeginFrame(identity,row.SourceOrdinal);
            await dispatch.DispatchInputAsync(row,current,default);current.CompleteAfterDurableEffectsRegistered();
            await barrier.WaitForQuiescenceAsync(default);
        }
    }

    [NativeFact]
    public async Task PreparedOrBootstrappedFlatCandidateRemainsImmediateUntilExplicitReplayAdmission()
    {
        var admission=new ReplayQuoteProjectionAdmission();
        // Product eligibility additionally checks real business activation and
        // exact ledger permission; neither is a substitute for this run phase.
        var prepared=await ProjectQuotes(true,_=>admission.IsActive);
        Assert.Equal(4,prepared.Batches.Count);
        admission.Admit();var running=await ProjectQuotes(true,_=>admission.IsActive);
        Assert.Equal(2,running.Batches.Count);Assert.Equal(prepared.Trades,running.Trades);
        admission.Retire();var retired=await ProjectQuotes(true,_=>admission.IsActive);
        Assert.Equal(4,retired.Batches.Count);
        Assert.Throws<InvalidOperationException>(admission.Admit);
    }

    [NativeFact]
    public async Task ActualProjectionFailureRetainsOriginalRowsAndPendingIdentityForFailedRunTeardown()
    {
        var identity=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(Start,identity);
        var barrier=new ReplayCausalBarrier(identity);var registry=new ReplayCausalWorkRegistry(clock,barrier);registry.RequireFrames();
        using var native=Native(clock);var publisher=Substitute.For<ITickAggregationEventPublisher>();publisher.IsRunning.Returns(true);
        var attempts=new List<FuturesTickQuoteDataChangedEvent>();var fail=true;
        publisher.PublishAsync(Arg.Any<FuturesTickQuoteDataChangedEvent>(),Arg.Any<ITickQuoteBufferLease>(),Arg.Any<CancellationToken>())
            .Returns(call=>
            {
                attempts.Add(call.Arg<FuturesTickQuoteDataChangedEvent>());
                if(fail)return ValueTask.FromException(new IOException("controlled durable projection failure"));
                call.Arg<ITickQuoteBufferLease>().Dispose();return ValueTask.CompletedTask;
            });
        var router=new TickLiveRouter(Substitute.For<ITickLiveEventPublisher>());router.Activate("ES20261218");
        using var pool=new TickQuoteBufferPool([(8,2)]);
        using var sink=new ReplayFuturesPublicationSink(clock,barrier,new(2026,11,4),
            new("GLBX.MDP3",new(2026,11,4),1,42,"ES20261218",AssetTypeId.Futures),publisher,pool,router,()=>true,new(()=>true),8);
        var dispatch=new NativeReplayFrameDispatcher(clock,barrier,native,sink,new Dictionary<string,uint>{{"es",1}},(_,_,_)=>ValueTask.CompletedTask,registry);
        var row=Row(1);var raw=row.Payload;raw.Presence=1;raw.Price=0;raw.TradeSize=0;raw.Action=raw.Side=0;row=row with{Payload=raw};
        clock.AdvanceClockTo(Start.AddSeconds(1));await dispatch.AcknowledgeNativeClockAsync(identity,clock.GetUtcNow(),default);
        var source=barrier.BeginFrame(identity,1);await dispatch.DispatchInputAsync(row,source,default);source.CompleteAfterDurableEffectsRegistered();
        await dispatch.AcknowledgeNativeClockAsync(identity,clock.GetUtcNow(),default);
        var flush=barrier.BeginFrame(identity,2);
        await Assert.ThrowsAsync<IOException>(()=>dispatch.FlushProjectionAsync(flush,default).AsTask());
        Assert.True(sink.HasPendingProjection);Assert.Equal(1,barrier.OutstandingCount);
        fail=false;await dispatch.FlushProjectionAsync(flush,default);
        Assert.Equal(attempts[0].Id,attempts[1].Id);Assert.Equal(attempts[0].CommandId,attempts[1].CommandId);
        Assert.Equal(attempts[0].TickDataId,attempts[1].TickDataId);Assert.Equal(Start.AddSeconds(1).UtcDateTime,attempts[1].ReceivedOn);
        Assert.False(sink.HasPendingProjection);flush.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(default);
    }

    static async Task<ProjectionResult> ProjectQuotes(bool buffer,Func<int,bool>? eligibility=null,bool flushTimer=false,bool invalidBooks=false,ushort capacity=8)
    {
        var identity=new ReplayGeneration(Guid.NewGuid(),1);
        var clock=new ReplayTimeProvider(Start,identity);var barrier=new ReplayCausalBarrier(identity);
        var registry=new ReplayCausalWorkRegistry(clock,barrier);registry.RequireFrames();
        using var native=Native(clock);
        var publisher=Substitute.For<ITickAggregationEventPublisher>();publisher.IsRunning.Returns(true);
        var quotes=new List<FuturesTickQuoteData>();var trades=new List<TickDataId>();var batches=new List<QuoteBatch>();
        publisher.PublishAsync(Arg.Any<FuturesTickQuoteDataChangedEvent>(),Arg.Any<ITickQuoteBufferLease>(),Arg.Any<CancellationToken>())
            .Returns(call=>
            {
                var packet=call.Arg<FuturesTickQuoteDataChangedEvent>();
                quotes.AddRange(packet.QuoteData.Buffer.Take(packet.QuoteData.Count));
                batches.Add(new(packet.QuoteCount,packet.ReceivedOn,MessageOrigins.Capture(packet,clock)));
                call.Arg<ITickQuoteBufferLease>().Dispose();return ValueTask.CompletedTask;
            });
        publisher.PublishAsync(Arg.Any<FuturesMarketPriceUpdatedRealtimeEvent>(),Arg.Any<CancellationToken>())
            .Returns(call=>{if(call.Arg<FuturesMarketPriceUpdatedRealtimeEvent>().SourceTrade is{} trade)trades.Add(trade.TickDataId);return ValueTask.CompletedTask;});
        var inline=new List<FuturesTickQuoteData>();var live=Substitute.For<ITickLiveEventPublisher>();
        live.PublishAsync(Arg.Any<LiveTickQuoteServiceEvent>(),Arg.Any<CancellationToken>())
            .Returns(call=>{inline.Add(call.Arg<LiveTickQuoteServiceEvent>().Quote);return ValueTask.CompletedTask;});
        var router=new TickLiveRouter(live);router.Activate("ES20261218");
        using var pool=new TickQuoteBufferPool([(1,4),(capacity,4)]);
        var current=0;
        using var sink=new ReplayFuturesPublicationSink(clock,barrier,new(2026,11,4),
            new("GLBX.MDP3",new(2026,11,4),1,42,"ES20261218",AssetTypeId.Futures),publisher,pool,router,()=>true,
            buffer?new ReplayQuoteProjectionPolicy(()=>eligibility?.Invoke(current)??true):null,buffer?capacity:(ushort)1);
        var dispatcher=new NativeReplayFrameDispatcher(clock,barrier,native,sink,new Dictionary<string,uint>{{"es",1}},
            (_,_,_)=>{Assert.False(sink.HasPendingProjection);return ValueTask.CompletedTask;},registry);
        long sequence=0;
        for(var n=1;n<=4;n++)
        {
            current=n;
            var row=Row(n);var raw=row.Payload;
            if(n!=3){raw.Presence=1;raw.Price=0;raw.TradeSize=0;raw.Action=0;raw.Side=0;row=row with{Payload=raw};}
            if(invalidBooks)
            {
                raw=row.Payload;
                if(n==1){raw.QuoteFlags=4;raw.Bid=raw.Ask=0;raw.BidSize=raw.AskSize=raw.BidCount=raw.AskCount=0;}
                if(n==2){raw.Bid=7_401_000_000_000;raw.Ask=7_400_000_000_000;}
                if(n==4){raw.BidSize=21;raw.AskSize=34;}
                row=row with{Payload=raw};
            }
            clock.AdvanceClockTo(ReplayInputMerge.ClockInstant(row.AvailabilityNs));
            await dispatcher.AcknowledgeNativeClockAsync(identity,clock.GetUtcNow(),default);
            var frame=barrier.BeginFrame(identity,++sequence);
            await dispatcher.DispatchInputAsync(row,frame,default);frame.CompleteAfterDurableEffectsRegistered();
            await barrier.WaitForQuiescenceAsync(default);
            Assert.Equal(n,inline.Count); // Inline book delivery never waits for batching.
            if(flushTimer&&n==2)
            {
                await dispatcher.AcknowledgeNativeClockAsync(identity,clock.GetUtcNow(),default);
                var timer=barrier.BeginFrame(identity,++sequence);
                await dispatcher.DispatchDueTimersAsync(clock,timer,default);timer.CompleteAfterDurableEffectsRegistered();
                await barrier.WaitForQuiescenceAsync(default);
            }
        }
        await dispatcher.AcknowledgeNativeClockAsync(identity,clock.GetUtcNow(),default);
        var terminal=barrier.BeginFrame(identity,++sequence);
        await dispatcher.FlushProjectionAsync(terminal,default);terminal.CompleteAfterDurableEffectsRegistered();
        await barrier.WaitForQuiescenceAsync(default);
        Assert.False(sink.HasPendingProjection);
        return new(quotes.ToArray(),trades.ToArray(),inline.ToArray(),batches,terminal.FrameId);
    }
}
