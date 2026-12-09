using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.Strategy.StrategyCatalog;
using TomasAI.IFM.Domain.Portfolio.OrderComposition.Model;
using TomasAI.IFM.Domain.Portfolio.OrderComposition.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.ServiceApi;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Futures.Option.Realtime;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Realtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.RegimeDiscovery;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Real logical scheduler and real services; storage/transport are held
/// test boundaries. No strategy outcome, finance posting or historical trade is claimed.</summary>
public sealed class ReplayBusinessServiceSchedulingTests
{
    [Fact]
    public async Task WorkflowPublicationRecoveryAwaitsActualPendingCommandInsideItsLogicalFrame()
    {
        using var s = new Scope(); using var journal = new WorkflowPublicationJournal();
        var context = Substitute.For<IIntrinsicTimeStrategyWorkflowRealtimeContext>(); context.IsReady.Returns(true);
        context.TimeProvider.Returns(s.Clock); context.Publications.Returns(journal);
        var owner = Substitute.For<IWorkflowPublicationOwner>(); context.PublicationOwner.Returns(owner);
        owner.ReconcileAsync(Arg.Any<WorkflowPublication>(), Arg.Any<IIntrinsicTimeStrategyWorkflowRealtimeContext>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<WorkflowPublicationDisposition?>(null), Task.FromResult<WorkflowPublicationDisposition?>(WorkflowPublicationDisposition.Accepted));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); Guid? frame = null;
        var view = new TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model.IntrinsicTimeStrategyWorkflowView
            { UpdatedAtUtc = s.Clock.GetUtcNow().UtcDateTime, ExpiresAtUtc = s.Clock.GetUtcNow().AddMinutes(1).UtcDateTime };
        var command = new TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands.FailRegimeDiscoveryCommand
            { CommandId = Guid.NewGuid(), EntityId = view.EntityId, WorkflowId = view.WorkflowId };
        journal.Prepare(Guid.NewGuid(), new('a', 64), view, Guid.Empty, command);
        context.SendAsync<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands.FailRegimeDiscoveryCommand, IntrinsicTimeStrategyWorkflowEntityId>(
            Arg.Any<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands.FailRegimeDiscoveryCommand>(), Arg.Any<IntrinsicTimeStrategyWorkflowEntityId>())
            .Returns(_ => { frame = s.Clock.ReplayFrameId; return new ValueTask(release.Task); });
        using var service = new WorkflowPublicationRecoveryService(() => context, NullLogger<WorkflowPublicationRecoveryService>.Instance, s.Clock, s.Scheduler);
        await s.JoinAsync(service, release, () => frame is not null, TimeSpan.FromMilliseconds(2200));
        Assert.Empty(journal.Pending());
    }

    sealed class Scope : IDisposable
    {
        internal readonly ReplayTimeProvider Clock = new(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        internal readonly ReplayCausalBarrier Barrier;
        internal readonly ReplayCausalWorkRegistry Registry;
        internal readonly ReplayBusinessScheduler Scheduler;
        internal Scope() { Barrier = new(Clock.Identity); Registry = new(Clock, Barrier); Scheduler = new(Clock, Barrier, Registry); }
        public void Dispose() => Scheduler.Dispose();
        internal async Task JoinAsync(BackgroundService service, TaskCompletionSource release, Func<bool> wasCalled, TimeSpan? hold = null)
        {
            await service.StartAsync(default);
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                while (Clock.NextTimerUtc is null) await Task.Delay(10, timeout.Token);
                Assert.False(wasCalled());
                var root = Barrier.BeginFrame(Clock.Identity, 1);
                using (Registry.EnterRoot(root))
                {
                    var callback = Scheduler.DispatchDueAsync(root, timeout.Token).AsTask();
                    while (!wasCalled() && !callback.IsCompleted) await Task.Delay(10, timeout.Token);
                    Assert.True(wasCalled()); Assert.False(callback.IsCompleted);
                    if (hold is { } duration)
                    {
                        await Task.Delay(duration, TimeProvider.System, timeout.Token);
                        Assert.False(callback.IsCompleted); // A physical send budget cannot abandon a replay writer.
                    }
                    release.SetResult(); await callback;
                }
                root.CompleteAfterDurableEffectsRegistered(); Assert.Equal(0, Barrier.OutstandingCount);
            }
            finally { release.TrySetResult(); await service.StopAsync(default); }
            Assert.Null(Clock.NextTimerUtc);
        }
    }

    [Fact]
    public async Task PortfolioPreparationAwaitsItsActualFinancialReadInsideTheLogicalFrame()
    {
        using var s = new Scope(); var transactions = Substitute.For<IPostgresEventTransaction>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); Guid? frame = null;
        transactions.ExecuteOnceAsync(Arg.Any<Func<EnlistedEventTransaction, CancellationToken, Task<PortfolioDecisionFinancialState>>>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                frame = s.Clock.ReplayFrameId; await release.Task;
                var now = s.Clock.GetUtcNow().UtcDateTime;
                return new PortfolioDecisionFinancialState(new() { PortfolioId = 101 }, 1, [], now, now.AddSeconds(3), 0);
            });
        var store = new PortfolioOrderCompositionStore(transactions, timeProvider: s.Clock);
        using var service = new PortfolioDecisionStatePreparationService(store, new(), new() { Enabled = true, PortfolioId = 101 },
            NullLogger<PortfolioDecisionStatePreparationService>.Instance, s.Clock, s.Scheduler);
        await s.JoinAsync(service, release, () => frame is not null);
    }

    [Fact]
    public async Task ItiQueueRecoveryAwaitsItsActualPageReadInsideTheLogicalFrame()
    {
        using var s = new Scope(); var transactions = Substitute.For<IPostgresEventTransaction>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); Guid? frame = null;
        transactions.ExecuteOnceAsync(Arg.Any<Func<EnlistedEventTransaction, CancellationToken, Task<IReadOnlyList<(string Entity, byte[] Payload)>>>>(), Arg.Any<CancellationToken>())
            .Returns(async _ => { frame = s.Clock.ReplayFrameId; await release.Task; return (IReadOnlyList<(string Entity, byte[] Payload)>)Array.Empty<(string Entity, byte[] Payload)>(); });
        using var service = new IntrinsicTimeSignalQueueRecoveryService(transactions, Substitute.For<IActorService>(), s.Clock,
            NullLogger<IntrinsicTimeSignalQueueRecoveryService>.Instance, s.Scheduler);
        await s.JoinAsync(service, release, () => frame is not null);
    }

    [Fact]
    public async Task WorkflowRecoveryAwaitsItsActualPageReadInsideTheLogicalFrame()
    {
        using var s = new Scope(); var transactions = Substitute.For<IPostgresEventTransaction>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); Guid? frame = null;
        transactions.ExecuteOnceAsync(Arg.Any<Func<EnlistedEventTransaction, CancellationToken, Task<IReadOnlyList<(Guid Id, byte[] Payload)>>>>(), Arg.Any<CancellationToken>())
            .Returns(async _ => { frame = s.Clock.ReplayFrameId; await release.Task; return (IReadOnlyList<(Guid Id, byte[] Payload)>)Array.Empty<(Guid Id, byte[] Payload)>(); });
        var context = Substitute.For<IIntrinsicTimeStrategyWorkflowRealtimeContext>(); context.IsReady.Returns(true);
        var resident = new WorkflowResidentStateRegistry();
        await using var executor = new WorkflowDecisionExecutor(1, 4, s.Clock);
        using var dispatcher = new WorkflowLocalDispatcher(() => context, resident, new(executor, s.Clock), NullLogger<WorkflowLocalDispatcher>.Instance, s.Clock);
        using var service = new WorkflowRuntimeRecoveryService(transactions, dispatcher, resident, new() { LocalDecisionRuntimeEnabled = true },
            NullLogger<WorkflowRuntimeRecoveryService>.Instance, s.Clock, s.Scheduler);
        await s.JoinAsync(service, release, () => frame is not null);
    }

    [Fact]
    public async Task TradeExpiryAwaitsItsActualPublicationAndCapturesTheTimerFrameOrigin()
    {
        using var s = new Scope(); var cache = new TradeRealtimeCacheRegistry(s.Clock);
        var trade = new EstablishedTradeDefinition { Id = new(101, 701, 1901, 1501), StrategyKind = TradeStrategyKind.IronCondor,
            Legs = [new() { TradeLegId = Guid.NewGuid(), ContractId = "synthetic-expiry" }] };
        var date = new DateOnly(2026, 11, 4); cache.Register(trade, date);
        cache.Apply(new FuturesOptionTickDataV2ReadModel("synthetic-expiry", date, 1, new(14, 30), 10, 9, 11, 1, 1, .2, 5000, .4, .01, 12, -3, .1)
            { SourceGeneration = Guid.NewGuid(), ObservedAtUtc = s.Clock.GetUtcNow(), ValidUntilUtc = s.Clock.GetUtcNow().AddSeconds(1) });
        s.Clock.AdvanceClockTo(s.Clock.GetUtcNow().AddSeconds(6));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var producer = Substitute.For<IActorProducer>(); TradeRealtimeSnapshotChangedEvent? publication = null;
        producer.SendAsync<TradeRealtimeSnapshotChangedEvent, TradeEntityId>(Arg.Any<ActorSubject>(), Arg.Any<TradeRealtimeSnapshotChangedEvent>(), Arg.Any<CancellationToken>())
            .Returns(call => { publication = call.Arg<TradeRealtimeSnapshotChangedEvent>(); return new ValueTask(release.Task); });
        using var service = new TradeRealtimeCacheExpiryService(cache, producer, NullLogger<TradeRealtimeCacheExpiryService>.Instance, s.Clock, s.Scheduler);
        await s.JoinAsync(service, release, () => publication is not null);
        Assert.NotNull(MessageOrigins.Get(publication!)); Assert.Equal(s.Clock.Identity.RunId, MessageOrigins.Get(publication!)!.RunId);
    }

    [Fact]
    public async Task OpeningHandoffRecoveryAwaitsItsActualPendingReadInsideTheLogicalFrame()
    {
        using var s = new Scope(); var transactions = Substitute.For<IPostgresEventTransaction>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); Guid? frame = null;
        transactions.ExecuteOnceAsync(Arg.Any<Func<EnlistedEventTransaction, CancellationToken, Task<IReadOnlyList<StrategyExecutionHandoffDefinition>>>>(), Arg.Any<CancellationToken>())
            .Returns(async _ => { frame = s.Clock.ReplayFrameId; await release.Task; return (IReadOnlyList<StrategyExecutionHandoffDefinition>)Array.Empty<StrategyExecutionHandoffDefinition>(); });
        using var service = new StrategyExecutionHandoffRecoveryService(Substitute.For<IActorService>(), Substitute.For<IDbContextFactory>(),
            Substitute.For<IPortfolioFinancialApi>(), transactions, s.Clock, Substitute.For<IPortfolioQueryApi>(),
            NullLogger<StrategyExecutionHandoffRecoveryService>.Instance, Substitute.For<IPortfolioTradeAccountingApi>(), s.Scheduler);
        await s.JoinAsync(service, release, () => frame is not null);
    }

    [Fact]
    public async Task WorkflowInputPreparationAwaitsItsActualConfigurationReadInsideTheLogicalFrame()
    {
        using var s = new Scope(); var configuration = Substitute.For<IConfigurationDbContext>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); Guid? frame = null;
        configuration.GetEffectiveRegimeDiscoveryAsync(Arg.Any<DateTime>(), Arg.Any<TimeFrameType>(), Arg.Any<CancellationToken>())
            .Returns(async _ => { frame = s.Clock.ReplayFrameId; await release.Task; return (ResolvedRegimeDiscoveryParameterSet?)null; });
        var runtime = Substitute.For<IParameterRuntimeSnapshot>();
        runtime.Resolve(Arg.Any<string>(), Arg.Any<TimeFrameType>()).Returns(new ParameterRuntimeResolution(false, false, null));
        var market = Substitute.For<IMarketDataApi>();
        var composition = new WorkflowCompositionInputCache(market, Substitute.For<ICompositionRoutePlanStore>(), new DatasetWorkerAdmissionRegistry(), s.Clock);
        var calendar = new MarketConditionEventRiskAdapter(Substitute.For<IDbContextFactory>(),
            Substitute.For<TomasAI.IFM.Domain.MarketData.Shared.ServiceApi.IDownloadLogQueryApi>());
        using var service = new WorkflowInputPreparationService(new() { Enabled = true }, configuration, Substitute.For<IStrategyDeploymentReader>(),
            new WorkflowSelectionConfigurationCache(s.Clock), new WorkflowPreparedConfigurationCache(), calendar, composition,
            NullLogger<WorkflowInputPreparationService>.Instance, runtime, s.Clock, s.Scheduler);
        await s.JoinAsync(service, release, () => frame is not null);
    }
}
