using TomasAI.IFM.Application.Backtesting.Replay;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayStageTimingsTests
{
    [Fact]
    public void Startup_is_excluded_and_success_failure_units_are_explicit()
    {
        var timings = new ReplayStageTimings();
        using (var ignored = timings.Begin(ReplayStage.SourceRead)) ignored.Succeed();
        Assert.All(timings.Snapshot().Stages, row => Assert.Equal(0, row.Count));
        Assert.False(timings.Snapshot().Complete);
        timings.Enable();
        using (var succeeded = timings.Begin(ReplayStage.SourceRead, 7)) succeeded.Succeed();
        using (timings.Begin(ReplayStage.SourceRead, 3)) { }
        var row = Assert.Single(timings.Snapshot().Stages, row => row.Name == "SourceRead");
        Assert.Equal(2, row.Count); Assert.Equal(1, row.Succeeded); Assert.Equal(1, row.Failed); Assert.Equal(10, row.Units);
        Assert.Equal(0, timings.Snapshot().ActiveScopes); Assert.True(timings.Snapshot().Complete);
        Assert.True(row.ElapsedTicks >= row.MaxTicks); Assert.True(row.MaxTicks >= 0);
        Assert.Equal(row.ElapsedTicks * 1000d / timings.Snapshot().StopwatchFrequency, row.ElapsedMilliseconds);
    }

    [Fact]
    public void Copies_dispose_once_and_stale_copies_cannot_mark_reused_slots_successful()
    {
        var timings = new ReplayStageTimings(); timings.Enable();
        var first = timings.Begin(ReplayStage.RawDispatch); var old = first;
        Assert.Equal(1, timings.Snapshot().ActiveScopes); Assert.False(timings.Snapshot().Complete);
        first.Succeed(); old.Succeed(); first.Dispose(); old.Dispose();
        var next = timings.Begin(ReplayStage.RawDispatch);
        old.Succeed(); old.Dispose(); next.Dispose();
        var row = Assert.Single(timings.Snapshot().Stages, row => row.Name == "RawDispatch");
        Assert.Equal(2, row.Count); Assert.Equal(1, row.Succeeded); Assert.Equal(1, row.Failed);
        Assert.Equal(0, timings.Snapshot().ActiveScopes); Assert.True(timings.Snapshot().Complete);
    }

    [Fact]
    public void Owners_are_bounded_foreign_handles_rejected_and_overflow_is_visible()
    {
        var timings = new ReplayStageTimings(); timings.Enable();
        for (var i = 0; i < ReplayStageTimings.MaximumOwners; i++)
            using (var scope = timings.BeginOwner(timings.RegisterOwner("owner-" + i))) scope.Succeed();
        var overflow = timings.RegisterOwner("extra-owner");
        using (var scope = timings.BeginOwner(overflow, 4)) scope.Succeed();
        Assert.Throws<ArgumentException>(() => new ReplayStageTimings().BeginOwner(overflow));
        var snapshot = timings.Snapshot();
        Assert.Equal(ReplayStageTimings.MaximumOwners + 1, snapshot.Owners.Length);
        Assert.Equal(1, snapshot.OwnerOverflowRegistrations);
        Assert.False(snapshot.Complete);
        Assert.Equal(4, Assert.Single(snapshot.Owners, row => row.Name == "OwnerOverflow").Units);
    }

    [Fact]
    public void Concurrent_scopes_do_not_lose_counts_and_exhaustion_does_not_block_business()
    {
        var timings = new ReplayStageTimings(); timings.Enable();
        Parallel.For(0, 4000, i => { using var scope = timings.Begin(ReplayStage.NativeApply); if (i % 2 == 0) scope.Succeed(); });
        var row = Assert.Single(timings.Snapshot().Stages, row => row.Name == "NativeApply");
        Assert.Equal(4000, row.Count); Assert.Equal(2000, row.Succeeded); Assert.Equal(2000, row.Failed);
        var held = new ReplayStageTimings.Scope[ReplayStageTimings.MaximumConcurrentScopes];
        for (var i = 0; i < held.Length; i++) held[i] = timings.Begin(ReplayStage.SourceRead);
        using (var overflow = timings.Begin(ReplayStage.SourceRead)) overflow.Succeed();
        foreach (var scope in held) scope.Dispose();
        Assert.Equal(1, timings.Snapshot().DroppedScopes);
        Assert.Equal(0, timings.Snapshot().ActiveScopes); Assert.False(timings.Snapshot().Complete);
    }

    [Fact]
    public void Enabled_scope_hot_path_has_no_per_call_heap_allocation()
    {
        var timings = new ReplayStageTimings(); timings.Enable();
        for (var i = 0; i < 100; i++) { using var warm = timings.Begin(ReplayStage.NativeClock); warm.Succeed(); }
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) { using var scope = timings.Begin(ReplayStage.NativeClock); scope.Succeed(); }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
