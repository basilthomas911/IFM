using TomasAI.IFM.Domain.MarketData.Feed.FuturesEodData.Realtime;
using TomasAI.IFM.Domain.MarketData.Feed.Shared;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.Events;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.TestSupport;

namespace TomasAI.IFM.Domain.MarketData.Feed.UnitTests.RealtimeDelivery;

[Collection("MarketPriceDeliverySafety")]
public sealed class VxCaptureBackpressureTests
{
    sealed class ReleaseOnDispose(TaskCompletionSource source) : IDisposable
    {
        public void Dispose() => source.TrySetResult();
    }
    static VixFuturesEodDataInsertedEvent Quote(string contract,decimal price) => new() {
        Id=Guid.NewGuid(),CommandId=Guid.NewGuid(),EntityId=new(contract,new(2026,11,27)),
        Subject=new(ActorType.Realtime,"FuturesEodData",VixFuturesEodDataInsertedEvent.Verb,contract),
        VixFuturesTickData=new(){ContractId=contract,ValueDate=new(2026,11,27),Price=price,Size=0}
    };
    static async Task WaitUntil(Func<bool> condition)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while(!condition()) await Task.Delay(10,timeout.Token);
    }

    [Fact]
    public async Task Full_capture_buffer_backpressures_VX_without_poisoning_the_delivery_lane_or_losing_extremes()
    {
        await using var fixture=new BufferedEodFixture(); fixture.Projector.MaximumPendingCaptures=2;
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cleanup=new ReleaseOnDispose(release);
        fixture.Send=async value=>{if(value is VixFuturesEodDataInsertedEvent){entered.TrySetResult();await release.Task;}};
        var contract="VX-PRESSURE-"+Guid.NewGuid().ToString("N");
        await fixture.Start();
        await fixture.Projector.ProcessRealtimeEventAsync(Quote(contract,20));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await fixture.Projector.ProcessRealtimeEventAsync(Quote(contract,22));
        var third=Quote(contract,19); var lane=new EodDeliveryLane();
        var blocked=lane.ExecuteAsync("third",async()=>{Assert.True(await fixture.Projector.ProcessRealtimeEventAsync(third));}).AsTask();
        await WaitUntil(()=>fixture.Projector.PendingCaptureWaiters==1);
        Assert.False(blocked.IsCompleted);
        Assert.Equal(2,fixture.Projector.PendingCaptures);
        Assert.True(CurrentVixEodCache.Shared.TryGet(contract,third.EntityId.ValueDate,out var before));
        Assert.Equal(22,before!.ClosePrice);
        release.TrySetResult();
        await blocked.WaitAsync(TimeSpan.FromSeconds(5));
        await lane.ExecuteAsync("next",()=>ValueTask.CompletedTask); // No stale failed-source fence.
        await fixture.Projector.StopAsync();
        Assert.Empty(fixture.Errors); Assert.Equal(0,fixture.Projector.PendingCaptureWaiters);
        Assert.Equal(3,fixture.Sent.OfType<VixFuturesEodDataInsertedCompleteEvent>().Count());
        Assert.True(CurrentVixEodCache.Shared.TryGet(contract,third.EntityId.ValueDate,out var after));
        Assert.Equal(22,after!.HighPrice); Assert.Equal(19,after.LowPrice); Assert.Equal(19,after.ClosePrice); Assert.Equal(0,after.Volume);
        await using var recovered=new BufferedEodFixture(fixture.Directory); await recovered.Start();
        await recovered.Projector.ProcessRealtimeEventAsync(third); await recovered.Projector.StopAsync();
        Assert.Empty(recovered.Sent);
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task Waiting_capture_can_be_cancelled_stopped_or_retired_before_durable_admission(int reason)
    {
        await using var fixture=new BufferedEodFixture(); fixture.Projector.MaximumPendingCaptures=1;
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cleanup=new ReleaseOnDispose(release);
        fixture.Send=async value=>{if(value is VixFuturesEodDataInsertedEvent){entered.TrySetResult();await release.Task;}};
        await fixture.Start(); var contract="VX-CANCEL-"+Guid.NewGuid().ToString("N");
        await fixture.Projector.ProcessRealtimeEventAsync(Quote(contract,20));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var cancellation=new CancellationTokenSource();
        var generation=new RealtimeActorGeneration();
        Task waiting;
        using(generation.Enter()) waiting=fixture.Projector.ProcessRealtimeEventAsync(Quote(contract,99),cancellation.Token).AsTask();
        await WaitUntil(()=>fixture.Projector.PendingCaptureWaiters==1);
        Task? stopping=null;
        if(reason==1) {stopping=fixture.Projector.StopAsync().AsTask(); await Assert.ThrowsAsync<InvalidOperationException>(()=>waiting.WaitAsync(TimeSpan.FromSeconds(5)));}
        else {if(reason==0)cancellation.Cancel();else generation.Retire();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>waiting.WaitAsync(TimeSpan.FromSeconds(5)));}
        release.TrySetResult();
        await (stopping??fixture.Projector.StopAsync().AsTask()).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0,fixture.Projector.PendingCaptureWaiters);
        Assert.Single(fixture.Sent.OfType<VixFuturesEodDataInsertedEvent>()); Assert.Empty(fixture.Errors);
    }
}
