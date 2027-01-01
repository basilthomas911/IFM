using NSubstitute;
using TomasAI.IFM.Domain.Application.Shared;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayStartupActivitiesTests
{
    static ApplicationStartupContext Context()=>new(new(2026,11,4),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid());
    [Fact]
    public async Task Normal_warmup_only_runs_after_due_data_preparation_is_joined()
    {
        var inner=Substitute.For<IApplicationStartupActivities>();var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        inner.WarmHistoricalAnalyticsAsync(Arg.Any<ApplicationStartupContext>(),Arg.Any<CancellationToken>()).Returns(ApplicationStartupActivityOutcome.Started);
        var adapter=new ReplayStartupActivities(inner,token=>release.Task.WaitAsync(token));
        var running=adapter.WarmHistoricalAnalyticsAsync(Context(),default).AsTask();
        Assert.False(running.IsCompleted);await inner.DidNotReceive().WarmHistoricalAnalyticsAsync(Arg.Any<ApplicationStartupContext>(),Arg.Any<CancellationToken>());
        release.SetResult();Assert.Equal(ApplicationStartupActivityOutcome.Started,await running);
        Assert.Same(inner,adapter.Inner);await inner.Received(1).WarmHistoricalAnalyticsAsync(Arg.Any<ApplicationStartupContext>(),Arg.Any<CancellationToken>());
    }
    [Fact]
    public async Task Failed_preparation_cannot_be_reported_as_normal_warmup_success()
    {
        var inner=Substitute.For<IApplicationStartupActivities>();var adapter=new ReplayStartupActivities(inner,token=>throw new IOException("Missing source."));
        await Assert.ThrowsAsync<IOException>(()=>adapter.WarmHistoricalAnalyticsAsync(Context(),default).AsTask());
        await inner.DidNotReceive().WarmHistoricalAnalyticsAsync(Arg.Any<ApplicationStartupContext>(),Arg.Any<CancellationToken>());
    }
}
