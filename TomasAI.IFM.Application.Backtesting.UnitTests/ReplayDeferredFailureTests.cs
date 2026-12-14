using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayDeferredFailureTests
{
    sealed class Fixture
    {
        internal readonly ReplayTimeProvider Clock = new(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        internal readonly ReplayCausalBarrier Barrier;
        internal readonly ReplayCausalWorkRegistry Registry;
        internal readonly ReplayCausalBarrier.Work Root;
        internal readonly IReplayDeferredWork Deferred;
        internal readonly MessageOrigin Origin;
        internal Fixture()
        {
            Barrier = new(Clock.Identity); Registry = new(Clock, Barrier); Registry.RequireFrames();
            Root = Barrier.BeginFrame(Clock.Identity, 1);
            using (Registry.EnterRoot(Root))
            {
                Origin = MessageOrigins.Capture(new object(), Clock);
                Deferred = Registry.RegisterDeferredWork(Origin, "iti-ordered/source-218")!;
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_work_faults_existing_and_future_waiters_without_completing(bool admitFirst)
    {
        var f = new Fixture(); if (admitFirst) f.Deferred.ConfirmAdmitted();
        var waiting = f.Barrier.WaitForQuiescenceAsync(default);
        var original = new IOException("Original resident processing failure"); f.Deferred.ReportFailure(original);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Same(original, error.InnerException); Assert.Contains("iti-ordered/source-218", error.Message);
        Assert.Contains(f.Origin.ReplayMessageId!.Value.ToString(), error.Message);
        Assert.Same(error, await Assert.ThrowsAsync<InvalidOperationException>(() => f.Barrier.WaitForQuiescenceAsync(default)));
        Assert.Equal(2, f.Barrier.OutstandingCount);
        Assert.Equal("FailedUnfinished", Assert.Single(f.Registry.CapturePendingWork().Items).Stage);
        Assert.Throws<InvalidOperationException>(() => f.Deferred.ConfirmCompleted());
        f.Root.CompleteAfterDurableEffectsRegistered(); Assert.Equal(1, f.Barrier.OutstandingCount);
        Assert.Throws<InvalidOperationException>(() => f.Barrier.BeginFrame(f.Clock.Identity, 2));
    }

    [Fact]
    public async Task Failed_child_wakes_projection_boundary_while_root_stays_outstanding()
    {
        var f = new Fixture(); var wait = f.Barrier.WaitForChildrenAsync(f.Root, default);
        f.Deferred.ConfirmAdmitted(); f.Deferred.ReportFailure(new IOException("IO failed"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => wait.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(2, f.Barrier.OutstandingCount);
    }

    [Fact]
    public async Task Consumer_failure_before_producer_admission_notification_is_not_false_completion()
    {
        var f = new Fixture(); using (f.Deferred.EnterProcessingContext()) f.Deferred.ReportFailure(new IOException("Inline consumer"));
        f.Deferred.ConfirmAdmitted(); // A late successful channel write notification is legitimate.
        Assert.Throws<InvalidOperationException>(() => f.Deferred.RejectBeforeAdmission());
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Barrier.WaitForQuiescenceAsync(default));
        Assert.Equal(2, f.Barrier.OutstandingCount);
    }

    [Fact]
    public async Task Rejected_channel_write_still_drains_normally_and_cannot_later_fault_a_completed_ticket()
    {
        var f = new Fixture(); f.Deferred.RejectBeforeAdmission(); f.Root.CompleteAfterDurableEffectsRegistered();
        await f.Barrier.WaitForQuiescenceAsync(default); Assert.Equal(0, f.Barrier.OutstandingCount);
        Assert.Throws<InvalidOperationException>(() => f.Deferred.ReportFailure(new IOException("late")));
    }

    [Fact]
    public async Task First_original_failure_is_retained_across_duplicate_failure_and_fence()
    {
        var f = new Fixture(); var first = new IOException("first"); f.Deferred.ReportFailure(first);
        f.Deferred.ReportFailure(new IOException("second")); f.Barrier.Fence();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Barrier.WaitForQuiescenceAsync(default));
        Assert.Same(first, error.InnerException); Assert.Equal(2, f.Barrier.OutstandingCount);
    }
    [Fact]
    public async Task Old_fenced_failure_cannot_poison_an_independent_generation()
    {
        var old = new Fixture(); old.Barrier.Fence(); var fresh = new Fixture();
        old.Deferred.ReportFailure(new IOException("old generation"));
        fresh.Deferred.ConfirmAdmitted(); fresh.Deferred.ConfirmCompleted(); fresh.Root.CompleteAfterDurableEffectsRegistered();
        await fresh.Barrier.WaitForQuiescenceAsync(default); Assert.Equal(0, fresh.Barrier.OutstandingCount);
        Assert.Equal(2, old.Barrier.OutstandingCount);
    }
}
