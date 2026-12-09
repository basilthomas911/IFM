using NSubstitute;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.MarketData.FinancialModelingPrep;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Application.Actor.UnitTests;

public sealed class BacktestingCalendarPreparationTests
{
    [Fact]
    public async Task ContainerConstructionDoesNotAdmitCalendarEvidenceBeforeThePreparationFrame()
    {
        var clock = new ReplayTimeProvider(new(2026, 11, 2, 0, 0, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(clock.Identity);
        var actors = Substitute.For<IActorService>();
        var logs = Substitute.For<IDownloadLogCommandApi>();
        var unavailable = new ReplayLocalFile(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"), 20, new('a', 64));
        var preparation = new ReplayCalendarPreparation(unavailable, clock, barrier, actors, logs);
        Assert.Same(clock, preparation.BusinessClock);
        await Assert.ThrowsAsync<InvalidOperationException>(() => preparation.ImportAsync(null!));
        var root = barrier.BeginFrame(clock.Identity, 1);
        using (clock.EnterReplayFrame(clock.Identity.RunId, clock.WorkerGenerationId, root.FrameId))
            await Assert.ThrowsAsync<FileNotFoundException>(() => preparation.ImportAsync(null!));
        root.CompleteAfterDurableEffectsRegistered();
        Assert.Empty(actors.ReceivedCalls());
        Assert.Empty(logs.ReceivedCalls());
    }
}
