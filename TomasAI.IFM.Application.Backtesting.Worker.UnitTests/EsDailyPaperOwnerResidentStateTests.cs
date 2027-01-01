using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.TradeBroker.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

// State/service lifetime tests only: no grant, broker execution, financial write or strategy replay.
public sealed class EsDailyPaperOwnerResidentStateTests
{
    static readonly DateTimeOffset Start = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    sealed record PaperState(EsDailyPaperOwner.RunContext Paper);
    sealed record Run(ResidentReplayRunContext Context, ReplayTimeProvider Clock, ReplayBusinessScheduler Scheduler);

    sealed class Accessor(ResidentReplayRunRouter router) : IEsDailyPaperRunContextAccessor
    {
        public EsDailyPaperOwner.RunContext RequireCurrent() => router.RequireCurrent().RequireState<PaperState>().Paper;
        public IEsDailyPaperRunContextLease CaptureCurrent() => new Lease(router.CaptureCurrent());
        sealed class Lease(ResidentReplayRunRouter.CapturedRun captured) : IEsDailyPaperRunContextLease
        {
            public EsDailyPaperOwner.RunContext Context => captured.Context.RequireState<PaperState>().Paper;
            public IDisposable Enter() => captured.Enter();
            public void Dispose() => captured.Dispose();
        }
    }

    static Run Register(ResidentReplayRunRouter router, DateTimeOffset? initial = null)
    {
        var clock = new ReplayTimeProvider(initial ?? Start, new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(clock.Identity);
        var work = new ReplayCausalWorkRegistry(clock, barrier);
        var scheduler = new ReplayBusinessScheduler(clock, barrier, work);
        var replay = new EsDailyReplayExecutionBinding(clock, scheduler, "PAPER", 1, 1, Guid.NewGuid());
        var state = new PaperState(new(Substitute.For<IServiceProvider>(), Substitute.For<ITradeBroker>(), new(), replay));
        return new(router.Register(clock, barrier, work, state), clock, scheduler);
    }

    static EsDailyPaperOwner Owner(IEsDailyPaperRunContextAccessor? accessor)
    {
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(accessor is null ? "Development" : "Backtesting");
        return new(null!, environment, null!, null!, null!, null!, null!, null!, null!, new(), new(), null!, null!,
            TimeProvider.System, NullLogger<EsDailyPaperOwner>.Instance, runContexts: accessor);
    }

    [Fact]
    public void SameOwnerSelectsFreshFinancialWaveAndDirtyStateWithoutResettingTheOwner()
    {
        var router = new ResidentReplayRunRouter();
        using var owner = Owner(new Accessor(router));
        var first = Register(router);
        var second = Register(router);
        using (router.EnterRun(first.Context))
        {
            owner.MarkWaveRecoveryPending("Original pending financial operation");
            owner.NotifyRamFinancialChange();
            Assert.True(owner.HasRamFinancialWork);
            Assert.Equal(1, owner.ReadWaveFinancialInput().AdmissionRevision);
        }
        using (router.EnterRun(second.Context))
        {
            Assert.False(owner.HasRamFinancialWork);
            Assert.Equal(0, owner.ReadWaveFinancialInput().AdmissionRevision);
            Assert.Equal("FinancialOwnerNotInitialized", owner.ReadWaveFinancialInput().Reason);
            Assert.Null(owner.ActiveGrant);
            Assert.Null(owner.ReadRamProtection());
            Assert.Equal(0, owner.AccountingReconciliations);
            Assert.Equal(0, owner.ReadSnapshotMonitorClockDiagnostics().Invocations);
        }
        using (router.EnterRun(first.Context))
        {
            Assert.True(owner.HasRamFinancialWork);
            Assert.Equal("Original pending financial operation", owner.ReadWaveFinancialInput().Reason);
        }
    }

    [Fact]
    public void OriginalCallbackUsesItsConcreteRunClockAndCannotMutateSuccessorState()
    {
        var router = new ResidentReplayRunRouter();
        var accessor = new Accessor(router);
        using var owner = Owner(accessor);
        var first = Register(router);
        var second = Register(router, Start.AddDays(1));
        IEsDailyPaperRunContextLease callback;
        using (router.EnterRun(first.Context)) callback = accessor.CaptureCurrent();
        using (callback)
        using (router.EnterRun(second.Context))
        {
            using (callback.Enter())
            {
                owner.MarkWaveRecoveryPending("Original callback");
                Assert.Same(first.Clock, callback.Context.Clock);
                Assert.Same(first.Clock, callback.Context.Replay.Scheduler.BusinessClock);
                Assert.Equal(Start, callback.Context.Clock.GetUtcNow());
                // Admission changes must not manufacture a newer financial observation cut.
                Assert.Null(owner.ReadWaveFinancialInput().ObservedNs);
            }
            Assert.Equal(0, owner.ReadWaveFinancialInput().AdmissionRevision);
            Assert.False(owner.HasRamFinancialWork);
        }
    }

    [Fact]
    public async Task ResidentBackgroundServiceStartsWithoutSelectingAnyRunOrInstallingItsScheduler()
    {
        var router = new ResidentReplayRunRouter();
        using var owner = Owner(new Accessor(router));
        var first = Register(router);
        var second = Register(router);
        await owner.StartAsync(CancellationToken.None);
        Assert.Empty(first.Scheduler.RegisteredOwners);
        Assert.Empty(second.Scheduler.RegisteredOwners);
        await owner.StopAsync(CancellationToken.None);
    }

    [Fact]
    public void SameResidentOwnerKeepsSeparateLogicalMonitorLeasesAndDisposesWithoutAnAmbientRun()
    {
        var router = new ResidentReplayRunRouter();
        using var owner = Owner(new Accessor(router));
        var first = Register(router);
        var second = Register(router);
        IDisposable firstMonitor, secondMonitor;
        using (router.EnterRun(first.Context))
        {
            firstMonitor = owner.InstallResidentRunMonitor();
            Assert.Throws<InvalidOperationException>(() => owner.InstallResidentRunMonitor());
        }
        using (router.EnterRun(second.Context)) secondMonitor = owner.InstallResidentRunMonitor();
        Assert.Equal(["EsDailyExecution.Monitor"], first.Scheduler.RegisteredOwners);
        Assert.Equal(["EsDailyExecution.Monitor"], second.Scheduler.RegisteredOwners);
        Assert.Throws<InvalidOperationException>(() => router.Release(first.Context));
        firstMonitor.Dispose();
        secondMonitor.Dispose();
        Assert.Empty(first.Scheduler.RegisteredOwners);
        Assert.Empty(second.Scheduler.RegisteredOwners);
        router.Release(first.Context);
        router.Release(second.Context);
    }

    [Fact]
    public void ResidentCallsRefuseMissingContextWhileUnscopedDevelopmentKeepsItsNormalPrivateState()
    {
        using var resident = Owner(new Accessor(new ResidentReplayRunRouter()));
        Assert.Throws<InvalidOperationException>(() => resident.ReadWaveFinancialInput());
        Assert.Throws<InvalidOperationException>(() => resident.NotifyRamFinancialChange());
        using var development = Owner(null);
        Assert.Equal(0, development.ReadWaveFinancialInput().AdmissionRevision);
        development.NotifyRamFinancialChange();
        development.MarkWaveRecoveryPending("Existing normal owner gate");
        Assert.True(development.HasRamFinancialWork);
        Assert.Equal("Existing normal owner gate", development.ReadWaveFinancialInput().Reason);
        Assert.Throws<InvalidOperationException>(() => development.InstallResidentRunMonitor());
    }
}
