using NSubstitute;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Workers;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.MarketData.Contracts.Ticker;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

/// <summary>Explicit synthetic intent/market substitutes for handoff ordering,
/// concurrency and failure tests; no historical trading qualification.</summary>
public sealed class ReplayEsCommittedSubscriptionsTests
{
    sealed class Fixture : IDisposable
    {
        internal readonly ReplayTimeProvider Clock = new(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        internal readonly ReplayCausalBarrier Barrier;
        internal readonly IDurableSubscriptionIntentStore Store = Substitute.For<IDurableSubscriptionIntentStore>();
        internal readonly ICompositionRoutePlanStore Plans = Substitute.For<ICompositionRoutePlanStore>();
        internal readonly IRustMarketDataApplicationServices Market = Substitute.For<IRustMarketDataApplicationServices, IReplayClockBinding>();
        internal readonly FuturesContractV3ReadModel Contract = new("ES20261218", "ES December", "ES", "ESZ6", "FUT", "USD", "CME", "50", new(2026, 12, 18), true, false)
            { MultiplierValue = 50, TickSize = .25m, DefinitionDigest = new('a', 64), SchemaVersion = 1, Dataset = "GLBX.MDP3", EvidenceId = "SyntheticTest" };
        internal CompositionRoutePlan Plan;
        internal DurableSubscriptionSnapshot Snapshot;
        internal bool Ready = true;
        internal readonly Guid Transition = Guid.NewGuid();
        internal ReplayEsCommittedSubscriptions Realizer { get; }
        internal Fixture()
        {
            Barrier = new(Clock.Identity); ((IReplayClockBinding)Market).BusinessClock.Returns(Clock);
            Plan = new CompositionRoutePlan(1, "", "GLBX.MDP3", default, [],
                [new(Contract.ContractId, "ES", "GLBX.MDP3", "CME", "USD", new(2026, 12, 18, 14, 30, 0, TimeSpan.Zero), 50, .25m, Contract.DefinitionDigest!)],
                [new DatasetSubscriptionContract { DomainContractId = Contract.ContractId, ProviderContractName = "ESZ6", AssetTypeId = AssetTypeId.Futures,
                    RootSymbol = "ES", Dataset = "GLBX.MDP3" }], null, null, null).Seal();
            Snapshot = new(1, "IFM", "GLBX.MDP3", 1, [new("IntrinsicTimeWorkflow:synthetic", 1, Guid.NewGuid(), new('b', 64),
                new("IntrinsicTime", "synthetic", "leg"), DurableAuthorityStatus.Active, "Committed", [new(Guid.NewGuid(), 1, SubscriptionLeasePurpose.Strategy,
                    new("Databento", "GLBX.MDP3", Contract.ContractId, "mbp-1", SubscriptionAssetKind.Futures, null, Plan.PlanId))])]);
            Store.ReadAsync("IFM", "GLBX.MDP3", Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(Snapshot));
            Plans.ReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<CompositionRoutePlan?>(Plan));
            Store.ReadPendingOutboxAsync("IFM", "GLBX.MDP3", 100, Arg.Any<CancellationToken>()).Returns([
                new(Transition, Guid.NewGuid(), Guid.NewGuid(), 1, "IntrinsicTimeWorkflow:synthetic", 1, DurableAuthorityStatus.Active, "Committed", Clock.GetUtcNow())]);
            Store.AcknowledgeOutboxAsync("IFM", "GLBX.MDP3", Transition, Arg.Any<CancellationToken>()).Returns(true);
            Market.IsDatabentoFeedUp().Returns(true);
            Market.StartStreamingFuturesTickDataAsync(Contract.ContractId, Arg.Any<TickerStreamOwner?>()).Returns(true);
            Market.StopStreamingFuturesTickDataAsync(Contract.ContractId, Arg.Any<TickerStreamOwner?>()).Returns(true);
            Realizer = new(Clock, Barrier, Store, Plans, Market, Contract, () => Ready);
        }
        internal IDisposable EnterFrame()
        {
            var root = Barrier.BeginFrame(Clock.Identity, 1);
            var scope = Clock.EnterReplayFrame(Clock.Identity.RunId, Clock.WorkerGenerationId, root.FrameId);
            return new Frame(root, scope);
        }
        sealed class Frame(ReplayCausalBarrier.Work root, IDisposable scope) : IDisposable
        { public void Dispose() { root.CompleteAfterDurableEffectsRegistered(); scope.Dispose(); } }
        public void Dispose() => Realizer.Dispose();
    }

    [Fact]
    public void FinalReaderCannotSubstituteAnIndependentEmptyIntentStore()
    {
        using var f = new Fixture();
        Assert.True(f.Realizer.UsesIntentStore(f.Store));
        Assert.False(f.Realizer.UsesIntentStore(Substitute.For<IDurableSubscriptionIntentStore>()));
    }

    [Fact]
    public async Task NormalIntentAndExactPlanMustBeRealizedBeforeAcknowledgingTheCommittedOutbox()
    {
        using var f = new Fixture(); using var frame = f.EnterFrame();
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Market.StartStreamingFuturesTickDataAsync(f.Contract.ContractId, Arg.Any<TickerStreamOwner?>()).Returns(release.Task);
        var pending = f.Realizer.ReconcileAsync(default);
        Assert.False(pending.IsCompleted);
        await f.Store.DidNotReceive().AcknowledgeOutboxAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        release.SetResult(true);
        var result = await pending;
        Assert.True(result!.AllRoutesReady); Assert.Equal(f.Clock.WorkerGenerationId, result.GenerationId);
        await f.Store.Received(1).AcknowledgeOutboxAsync("IFM", "GLBX.MDP3", f.Transition, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ConcurrentRevisionChangeRetainsOutboxWithoutReportingReady()
    {
        using var f = new Fixture(); using var frame = f.EnterFrame(); var first = f.Snapshot;
        f.Store.ReadAsync("IFM", "GLBX.MDP3", Arg.Any<CancellationToken>()).Returns(Task.FromResult(first), Task.FromResult(first with { Revision = 2 }));
        Assert.False((await f.Realizer.ReconcileAsync(default))!.AllRoutesReady);
        await f.Store.DidNotReceiveWithAnyArgs().AcknowledgeOutboxAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task PlanWithChangedEconomicsCannotRealizeOrAcknowledge()
    {
        using var f = new Fixture(); using var frame = f.EnterFrame();
        f.Plan = (f.Plan with { Futures = [f.Plan.Futures[0] with { Multiplier = 1 }] }).Seal();
        await Assert.ThrowsAsync<InvalidDataException>(() => f.Realizer.ReconcileAsync(default));
        await f.Market.DidNotReceiveWithAnyArgs().StartStreamingFuturesTickDataAsync(default!, default);
        await f.Store.DidNotReceiveWithAnyArgs().AcknowledgeOutboxAsync(default!, default!, default, default);
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task UnknownAuthorityOrUnhealthyRealBookRetainsPendingHandoff(bool unknown)
    {
        using var f = new Fixture(); using var frame = f.EnterFrame();
        if (unknown) f.Snapshot = f.Snapshot with { Authorities = [f.Snapshot.Authorities[0] with { Status = DurableAuthorityStatus.Unknown }] };
        else f.Market.IsDatabentoFeedUp().Returns(false);
        Assert.False((await f.Realizer.ReconcileAsync(default))!.AllRoutesReady);
        await f.Store.DidNotReceiveWithAnyArgs().AcknowledgeOutboxAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task FailedAcknowledgementIsVisibleAndAnIdenticalRetryKeepsTheSameRunGeneration()
    {
        using var f = new Fixture(); using var frame = f.EnterFrame();
        f.Store.AcknowledgeOutboxAsync("IFM", "GLBX.MDP3", f.Transition, Arg.Any<CancellationToken>()).Returns(false, true);
        await Assert.ThrowsAsync<IOException>(() => f.Realizer.ReconcileAsync(default));
        Assert.Equal(f.Clock.WorkerGenerationId, (await f.Realizer.ReconcileAsync(default))!.GenerationId);
    }

    [Fact]
    public async Task StartupCannotRealizeBusinessLeasesAndActiveBusinessCannotReconcileOutsideAFrame()
    {
        using var f = new Fixture(); f.Ready = false;
        Assert.False((await f.Realizer.ReconcileAsync(default))!.AllRoutesReady);
        await f.Market.DidNotReceiveWithAnyArgs().StartStreamingFuturesTickDataAsync(default!, default);
        f.Ready = true; await Assert.ThrowsAsync<InvalidOperationException>(() => f.Realizer.ReconcileAsync(default));
        await f.Store.Received(1).ReadAsync("IFM", "GLBX.MDP3", Arg.Any<CancellationToken>());
    }
}
