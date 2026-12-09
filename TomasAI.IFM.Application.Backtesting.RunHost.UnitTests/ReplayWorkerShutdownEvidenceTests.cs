using TomasAI.IFM.Application.Backtesting.RunHost;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayWorkerShutdownEvidenceTests
{
    static ReplayWorkerShutdownEvidence Joined()
    {
        var actual = new DateTimeOffset(2026,11,3,23,5,2,TimeSpan.Zero);
        return new(DateTimeOffset.UtcNow,actual,actual,3,"Retained original input still requires reconciliation",
            true,true,true,true,true,true,DateTimeOffset.UtcNow);
    }

    [Fact]
    public void Clean_explicit_stop_is_distinct_from_replay_success_and_retains_unfinished_work()
    {
        var proof=Joined();
        Assert.True(ReplayWorkerShutdownEvidence.IsCleanStartupStop(new OperationCanceledException(),true,false,proof));
        Assert.Equal(proof.LogicalBeforeUtc,proof.LogicalAfterUtc);
        Assert.Equal(3,proof.OutstandingCausalWork);Assert.NotNull(proof.PendingBusinessFailure);
    }

    [Theory][InlineData("not-requested")][InlineData("deadline")][InlineData("protocol")][InlineData("aggregate")]
    [InlineData("admission")][InlineData("actors")][InlineData("supervisor")][InlineData("application")]
    [InlineData("native")][InlineData("resources")][InlineData("clock")][InlineData("completion")]
    public void Cancellation_cannot_hide_failed_cleanup_or_a_different_failure(string change)
    {
        var proof=Joined();
        proof=change switch{
            "admission"=>proof with{SourceAdmissionClosed=false},"actors"=>proof with{ActorsJoined=false},
            "supervisor"=>proof with{SupervisorStopped=false},"application"=>proof with{ApplicationStopped=false},
            "native"=>proof with{NativeJoined=false},"resources"=>proof with{ResourcesReleased=false},
            "clock"=>proof with{LogicalAfterUtc=null},"completion"=>proof with{PhysicalCompletedAtUtc=null},_=>proof};
        Exception failure=change switch { "protocol"=>new InvalidDataException("Broken native protocol"),
            "aggregate"=>new AggregateException(new OperationCanceledException(),new InvalidDataException("Cleanup failed")),
            _=>new OperationCanceledException() };
        Assert.False(ReplayWorkerShutdownEvidence.IsCleanStartupStop(failure,change!="not-requested",change=="deadline",proof));
    }
}
