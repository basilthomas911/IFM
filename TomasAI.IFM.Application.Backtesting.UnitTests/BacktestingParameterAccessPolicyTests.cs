using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Reset;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class BacktestingParameterAccessPolicyTests
{
    [Fact]
    public void OnlyAnAdmittedMatchingRunCanPublishAndCompletedFramesCannotBeReused()
    {
        var identity = new ReplayGeneration(Guid.NewGuid(), 1);
        var clock = new ReplayTimeProvider(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), identity);
        var barrier = new ReplayCausalBarrier(identity);
        var targets = new BacktestingRunTargets(identity, new('a', 32), Path.GetFullPath(Path.GetTempPath()));
        var policy = new BacktestingParameterAccessPolicy("Backtesting", clock, barrier, targets);
        policy.Demand(ParameterCapability.Read);
        Assert.Throws<UnauthorizedAccessException>(() => policy.Demand(ParameterCapability.Publish));
        var work = barrier.BeginFrame(identity, 1);
        using (clock.EnterReplayFrame(identity.RunId, clock.WorkerGenerationId, work.FrameId))
        {
            policy.Demand(ParameterCapability.Author); policy.Demand(ParameterCapability.Publish); policy.Demand(ParameterCapability.Assign);
            Assert.Throws<UnauthorizedAccessException>(() => policy.Demand(ParameterCapability.Retire));
            work.CompleteAfterDurableEffectsRegistered();
            Assert.Throws<InvalidOperationException>(() => policy.Demand(ParameterCapability.Author));
        }
        Assert.Throws<UnauthorizedAccessException>(() => new BacktestingParameterAccessPolicy("Development", clock, barrier, targets));
        Assert.Throws<UnauthorizedAccessException>(() => new BacktestingParameterAccessPolicy("Backtesting", clock, barrier,
            new(new(Guid.NewGuid(), 1), new('a', 32), Path.GetFullPath(Path.GetTempPath()))));
    }
}
