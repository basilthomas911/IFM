using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Framework.MarketData.DataBento;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

/// <summary>Adapter lifecycle tests with explicitly synthetic native source data.
/// These do not qualify any historical strategy, warmup or emulator round trip.</summary>
public sealed class ReplayFuturesApplicationServicesTests
{
    [NativeFact]
    public async Task Product_queries_use_the_normal_run_owned_catalog_and_retain_unavailable_results()
    {
        await using var f=new Fixture();await f.PrepareAsync();await using var application=f.App;
        var family=TomasAI.IFM.Domain.Reference.Shared.ViewModels.TradeStrategyFamilyType.Futures;
        await Assert.ThrowsAsync<ReplayNoCoverageException>(()=>application.GetTradeStrategySymbolsAsync(family));
        var store=Substitute.For<TomasAI.IFM.Application.MarketData.Contracts.IInstrumentDefinitionStore>();
        application.BindProductCatalog(new TomasAI.IFM.Application.MarketData.TradeStrategySymbols.StoredInstrumentDefinitionSymbolCatalog(store));
        var unavailable=await application.GetTradeStrategySymbolsAsync(family);
        Assert.False(unavailable.Success);Assert.Contains("not been loaded",unavailable.ErrorMessage);
        var snapshot=new TomasAI.IFM.Application.MarketData.Contracts.InstrumentDefinitionSnapshot(Guid.NewGuid(),Start.UtcDateTime,1,["GLBX.MDP3"]);
        store.GetSnapshotAsync(Arg.Any<CancellationToken>()).Returns(snapshot);
        var row=new TomasAI.IFM.Domain.MarketData.Shared.ViewModels.TradeStrategySymbolReadModel {Id=19,Symbol="ES",Currency="USD",Exchange="XCME",Description="Controlled persisted ES product"};
        store.GetSymbolsAsync(snapshot.Id,family,Arg.Any<CancellationToken>()).Returns([row]);
        var available=await application.GetTradeStrategySymbolsAsync(family);
        Assert.True(available.Success);Assert.Equal(row,Assert.Single(available.Value!));
        Assert.Throws<InvalidOperationException>(()=>application.BindProductCatalog(new TomasAI.IFM.Application.MarketData.TradeStrategySymbols.StoredInstrumentDefinitionSymbolCatalog(store)));
        using var stop=new CancellationTokenSource();stop.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(()=>application.GetTradeStrategySymbolsAsync(family,stop.Token));
        await application.DisposeAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(()=>application.GetTradeStrategySymbolsAsync(family));
    }
    sealed class BoundHost(ReplayTimeProvider clock) : ReplayHostServicesBase,
        TomasAI.IFM.Shared.EventModelActor.Contracts.IReplayClockBinding
    { public TimeProvider BusinessClock => clock; }

    [NativeFact]
    public async Task Prepared_native_core_route_is_quiet_until_qualified_start_and_survives_consumer_release()
    {
        await using var f=new Fixture();await f.PrepareAsync();await using var application=f.App;
        await using var api=new RustMarketDataApi(application,new BoundHost(f.Clock),
            TomasAI.IFM.Application.MarketData.Contracts.MarketDataRecoveryOwnership.FileReplay);
        Assert.True(api.CoreFuturesRoutesAreRuntimeOwned);
        await ReplayEsMarketDataOwner.AdmitPreparedCoreRouteAsync(application,f.Clock,Date,"ES20261218");
        Assert.False(api.IsTickDataStreamActive("ES20261218"));
        Assert.False(api.IsDatabentoFeedUp());
        await Assert.ThrowsAsync<ReplayNoCoverageException>(()=>api.StartAsync(Date));
        await f.PublishAsync();await api.StartAsync(Date);
        Assert.True(api.IsTickDataStreamActive("ES20261218"));
        // A consumer cannot accidentally release the native owner's lease.
        await api.StartStreamingFuturesTickDataAsync("ES20261218");
        await api.StopStreamingFuturesTickDataAsync("ES20261218");
        Assert.True(api.IsTickDataStreamActive("ES20261218"));
        await api.StopAsync(Date);
        Assert.False(api.IsTickDataStreamActive("ES20261218"));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>ReplayEsMarketDataOwner.AdmitPreparedCoreRouteAsync(application,f.Clock,Date,"ES20261218"));
    }

    sealed class NativeFactAttribute : FactAttribute
    {
        public NativeFactAttribute()
        { if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY"))) Skip = "Requires actual native catalog and replay book."; }
    }
    static readonly DateTimeOffset Start = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    static readonly DateOnly Date = new(2026, 11, 4);
    static readonly ulong Ns = (ulong)(Start.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;
    static string Definition(int quantity = 50) => JsonSerializer.Serialize(new {
        hd = new { rtype = 19, publisher_id = 1, instrument_id = 42, ts_event = (Ns - 100).ToString() },
        ts_recv = (Ns - 100).ToString(), raw_symbol = "ESZ6", asset = "ES", instrument_class = "F",
        security_update_action = "A", underlying_id = 0, currency = "USD", exchange = "XCME", unit_of_measure = "IPNT",
        min_price_increment = "250000000", min_price_increment_amount = "125000000", display_factor = "10000000",
        unit_of_measure_qty = ((long)quantity * 1_000_000_000).ToString(), expiration = "1797604200000000000",
        contract_multiplier = int.MaxValue, security_type = "FUT" });
    sealed class EndSink : IReplayPublicationSink
    {
        public ValueTask DispatchAsync(LivePublication publication, ReplayGeneration generation,
            ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation) => ValueTask.CompletedTask;
    }
    sealed class Fixture : IAsyncDisposable
    {
        internal readonly ReplayTimeProvider Clock = new(Start, new(Guid.NewGuid(), 1));
        internal readonly NativeMarketDataRuntime Parser;
        internal readonly NativeReplayEpoch Epoch;
        internal readonly ReplayMarketState Market;
        internal readonly ReplayCausalBarrier Barrier;
        internal NativeContractCatalog Catalog = null!;
        internal readonly DatasetWorkerAdmissionRegistry Admissions = new();
        internal ReplayFuturesApplicationServices App
        {
            get
            {
                var app = new ReplayFuturesApplicationServices(Catalog, Market, Clock, Date, TimeSpan.FromSeconds(5));
                var identity = new DatasetWorkerAdmission("GLBX.MDP3", Date, Clock.Identity.RunId, Clock.WorkerGenerationId, 1);
                Admissions.Admit(identity); app.BindDatasetAdmission(Admissions, identity); return app;
            }
        }
        long sequence;
        internal Fixture()
        {
            var path = Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY")!;
            Parser = new(path);
            Epoch = new(path, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))), Clock.WorkerGenerationId, Date, Start);
            Epoch.Register(42, 1, "ES20261218", 250_000_000, true); Epoch.RegisterSource(1, [42]); Epoch.CompleteWarmup(42);
            Barrier = new(Clock.Identity);
            Market = new(Clock, Barrier, Date, [new("ES20261218", 42, 1, MarketDataLane.FuturesGlbx)], new EndSink());
        }
        internal async Task PrepareAsync(int quantity = 50)
        {
            Parser.ConfigureCatalog(64, 1_048_576);
            await Parser.HydrateCatalogAsync(Lines());
            Catalog = new(Parser, new() { FeedOptions = DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development, "GLBX.MDP3"),
                Contracts = [new DatabentoContractRegistration { DomainContractId = "ES20261218", ProviderContractName = "ESZ6",
                    AssetTypeId = AssetTypeId.Futures, Dataset = "GLBX.MDP3", OnTheRun = true }] }, Clock);
            async IAsyncEnumerable<CatalogSourceLine> Lines() { yield return new("GLBX.MDP3", Definition(quantity)); await Task.CompletedTask; }
        }
        internal async Task PublishAsync(bool invalid = false)
        {
            var root = Barrier.BeginFrame(Clock.Identity, ++sequence);
            using var scope = Clock.EnterReplayFrame(Clock.Identity.RunId, Clock.WorkerGenerationId, root.FrameId);
            var frame = new ReplayMarketFrame { Source = 1, Ordinal = (ulong)sequence, Sequence = (ulong)sequence,
                AvailableNs = (long)Ns, EventNs = (long)Ns, ReceiveNs = (long)Ns, Instrument = 42, Publisher = 1,
                ProviderSequence = (uint)sequence, Schema = 2, Presence = 3, Bid = 7_399_750_000_000,
                Ask = invalid ? 0 : 7_400_000_000_000, AskSize = invalid ? 0u : 5u, BidSize = 5,
                QuoteFlags = invalid ? (byte)4 : (byte)0, Price = 7_400_000_000_000, TradeSize = 1, Action = (byte)'T' };
            var result = Epoch.Apply(frame);
            if (result.Count > 0) await Market.DispatchAsync(result.First, Clock.Identity, root, CancellationToken.None);
            if (result.Count > 1) await Market.DispatchAsync(result.Second, Clock.Identity, root, CancellationToken.None);
            root.CompleteAfterDurableEffectsRegistered(); Epoch.Acknowledge((ulong)sequence);
        }
        public async ValueTask DisposeAsync() { Market.Dispose(); Epoch.Dispose(); await Parser.DisposeAsync(); }
    }

    [NativeFact]
    public async Task Native_health_reports_only_the_exact_current_supervised_admission_and_never_old_or_foreign_identity()
    {
        await using var f = new Fixture(); await f.PrepareAsync(); await f.PublishAsync();
        await using var app = new ReplayFuturesApplicationServices(f.Catalog, f.Market, f.Clock, Date, TimeSpan.FromSeconds(5));
        await app.StartAsync(Date);
        Assert.False(app.GetFuturesMarketHealth("ES20261218").Healthy);
        Assert.Equal("", app.GetFuturesMarketHealth("ES20261218").Generation);
        var identity = new DatasetWorkerAdmission("GLBX.MDP3", Date, f.Clock.Identity.RunId, f.Clock.WorkerGenerationId, 7);
        Assert.Throws<InvalidOperationException>(() => app.BindDatasetAdmission(f.Admissions, identity));
        f.Admissions.Admit(identity); app.BindDatasetAdmission(f.Admissions, identity);
        var health = app.GetFuturesMarketHealth("ES20261218"); Assert.True(health.Healthy);
        Assert.Equal($"GLBX.MDP3|{f.Clock.Identity.RunId:N}|{f.Clock.WorkerGenerationId:N}|7", health.Generation);
        var foreign = identity with { WorkerInstanceId = Guid.NewGuid() };
        f.Admissions.Admit(foreign);
        Assert.False(app.GetFuturesMarketHealth("ES20261218").Healthy);
        Assert.Equal("", app.GetFuturesMarketHealth("ES20261218").Generation);
        Assert.Throws<InvalidOperationException>(() => app.BindDatasetAdmission(f.Admissions, foreign));
        f.Admissions.Admit(identity); app.BindDatasetAdmission(f.Admissions, identity);
        f.Admissions.Close(identity.Dataset, identity.GenerationId);
        Assert.False(app.GetFuturesMarketHealth("ES20261218").Healthy);
        Assert.Throws<InvalidOperationException>(() => app.BindDatasetAdmission(f.Admissions, identity with { ValueDate = Date.AddDays(1) }));
        await app.StopAsync(Date);
        f.Admissions.Admit(identity);
        Assert.Throws<InvalidOperationException>(() => app.BindDatasetAdmission(f.Admissions, identity));
    }

    [NativeFact]
    public async Task StartupRefusesUnprimedStateAndExposesExactNativeContractAfterPriming()
    {
        await using var f = new Fixture(); await f.PrepareAsync(); await using var app = f.App;
        Assert.False(app.GetRuntimeStatus().IsRunning);
        await Assert.ThrowsAsync<ReplayNoCoverageException>(() => app.StartAsync(Date));
        await f.PublishAsync(); await app.StartAsync(Date);
        Assert.True(app.GetFuturesMarketHealth("ES20261218").Healthy);
        Assert.Equal(1, app.GetFuturesMarketHealth("ES20261218").Sequence);
        Assert.Equal(7400m, await app.GetFuturesPriceAsync("ES20261218"));
        Assert.Equal("50", (await app.GetFuturesContractAsync("ES20261218"))!.Multiplier);
        Assert.True(app.TryGetOnTheRunFuturesContract("ES", out var selected));
        Assert.Equal("ES20261218", selected.ContractId);
        Assert.False(app.TryGetOnTheRunFuturesContract("VX", out _));
        await Assert.ThrowsAsync<ReplayNoCoverageException>(() => app.GetFuturesContractAsync("VX20261118"));
        Assert.False(app.TryGetFuturesTermStructureContracts("ES", out _));
        Assert.False(app.TryGetFuturesTermStructureContracts("VX", out _));
        await Assert.ThrowsAsync<ReplayNoCoverageException>(() => app.GetFuturesContractAsync("NQ20261218"));
        await Assert.ThrowsAsync<ReplayNoCoverageException>(() => app.GetFuturesOptionContractAsync("uncovered"));
        await Assert.ThrowsAsync<ReplayNoCoverageException>(() => app.UpdateOnTheRunFuturesContractAsync("ES", Date, forceProviderRefresh: true));
    }

    [NativeFact]
    public async Task InvalidBookAndLogicalAgeRemoveHealthAndStoppedReadersStayFenced()
    {
        await using var f = new Fixture(); await f.PrepareAsync(); await using var app = f.App;
        await f.PublishAsync(); await app.StartAsync(Date);
        var reader = app.GetFuturesLastPriceReader("ES20261218");
        Assert.True(reader.TryGetLastTrade(out _));
        await f.PublishAsync(invalid: true); Assert.False(app.GetFuturesMarketHealth("ES20261218").Healthy);
        await f.PublishAsync(); Assert.True(app.GetFuturesMarketHealth("ES20261218").Healthy);
        f.Clock.AdvanceClockTo(Start.AddSeconds(6)); Assert.False(app.IsDatabentoFeedUp());
        await app.StopAsync(Date);
        Assert.False(reader.TryGetLastTrade(out _)); Assert.False(app.GetRuntimeStatus().IsRunning);
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.StartAsync(Date));
    }

    [NativeFact]
    public async Task BackendReadinessUsesTheActualNativeBookAndReportsOnlyTheSelectedEsDataset()
    {
        await using var f = new Fixture(); await f.PrepareAsync(); await using var app = f.App;
        var stopped = app.CaptureBackendStatus(); Assert.False(stopped.Ready); Assert.False(Assert.Single(stopped.Datasets).Healthy);
        await f.PublishAsync(); await app.StartAsync(Date);
        var ready = app.CaptureBackendStatus(); Assert.True(ready.Ready);
        Assert.Equal(TomasAI.IFM.Application.MarketData.Contracts.MarketDataRecoveryOwnership.FileReplay, ready.RecoveryOwnership);
        var dataset = Assert.Single(ready.Datasets);
        Assert.Equal("Futures", dataset.Role); Assert.Equal("GLBX.MDP3", dataset.Dataset);
        Assert.True(dataset.Healthy); Assert.Equal(f.Clock.WorkerGenerationId, dataset.GenerationId);
        await f.PublishAsync(invalid: true);
        var withdrawn = Assert.Single(app.CaptureBackendStatus().Datasets);
        Assert.False(withdrawn.Healthy); Assert.NotNull(withdrawn.Error);
        await f.PublishAsync(); Assert.True(Assert.Single(app.CaptureBackendStatus().Datasets).Healthy);
        f.Clock.AdvanceClockTo(Start.AddSeconds(6)); Assert.True(Assert.Single(app.CaptureBackendStatus().Datasets).Healthy);
        Assert.False(app.GetFuturesMarketHealth("ES20261218").Healthy);
    }

    [NativeFact]
    public async Task CompositionFreezesActualNativeQuoteThroughNormalSnapshotValidationAndRetainsTheAcceptedCapture()
    {
        await using var f = new Fixture(); await f.PrepareAsync(); await using var app = f.App;
        await f.PublishAsync(); await app.StartAsync(Date);
        var store = Substitute.For<ICompositionPreparationStore>(); var plans = Substitute.For<ICompositionRoutePlanStore>();
        CompositionPreparation? committed = null;
        store.ReadAsync(Arg.Any<CompositionPreparationKey>(), Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(committed));
        store.CommitAsync(Arg.Any<CompositionPreparation>(), Arg.Any<CancellationToken>()).Returns(call =>
            Task.FromResult(committed ??= call.Arg<CompositionPreparation>()));
        var contract = (await app.GetFuturesContractAsync("ES20261218"))!;
        var preparation = new ReplayEsCompositionPreparation(f.Clock, f.Barrier, app, store, plans, contract, Date, () => true);
        var key = new CompositionPreparationKey(Guid.NewGuid(), 1, new('a', 64));
        var plan = new CompositionMarketDataPlan { ValueDate = Date, ScopeComplete = true,
            Futures = [ReplayEsCompositionPreparation.Definition(contract)] };
        var root = f.Barrier.BeginFrame(f.Clock.Identity, 2);
        using (f.Clock.EnterReplayFrame(f.Clock.Identity.RunId, f.Clock.WorkerGenerationId, root.FrameId))
        {
            var first = await preparation.PrepareAsync(key, plan, "Daily", Start.AddSeconds(5), default);
            Assert.Null(first.Failure); Assert.NotNull(first.Preparation); CompositionPreparationService.Validate(first.Preparation);
            var quote = Assert.Single(first.Preparation.Snapshot.Instruments).Instrument.Quote!;
            Assert.Equal(7399.75m, quote.Bid); Assert.Equal(7400m, quote.Ask); Assert.Equal(Start, quote.EventAtUtc);
            Assert.Equal(f.Clock.WorkerGenerationId, quote.GenerationId); Assert.Null(first.Preparation.DiscoveryLease);
            var again = await preparation.PrepareAsync(key, plan, "Daily", Start.AddSeconds(5), default);
            Assert.Same(first.Preparation, again.Preparation);
            await store.Received(1).CommitAsync(Arg.Any<CompositionPreparation>(), Arg.Any<CancellationToken>());
        }
        root.CompleteAfterDurableEffectsRegistered();
        f.Clock.AdvanceClockTo(Start.AddSeconds(2));
        var later = f.Barrier.BeginFrame(f.Clock.Identity, 3);
        using (f.Clock.EnterReplayFrame(f.Clock.Identity.RunId, f.Clock.WorkerGenerationId, later.FrameId))
            Assert.Equal("AcceptedSnapshotExpired", (await preparation.PrepareAsync(key, plan, "Daily", Start.AddSeconds(5), default)).Failure!.Code);
        later.CompleteAfterDurableEffectsRegistered();
    }

    [NativeFact]
    public async Task CompositionRejectsUnframedBusinessAndDoesNotCommitAnUnavailableNativeQuote()
    {
        await using var f = new Fixture(); await f.PrepareAsync(); await using var app = f.App;
        await f.PublishAsync(); await app.StartAsync(Date); await f.PublishAsync(invalid: true);
        var store = Substitute.For<ICompositionPreparationStore>(); var plans = Substitute.For<ICompositionRoutePlanStore>();
        var contract = (await app.GetFuturesContractAsync("ES20261218"))!;
        var preparation = new ReplayEsCompositionPreparation(f.Clock, f.Barrier, app, store, plans, contract, Date, () => true);
        var key = new CompositionPreparationKey(Guid.NewGuid(), 1, new('a', 64));
        var plan = new CompositionMarketDataPlan { ValueDate = Date, ScopeComplete = true, Futures = [ReplayEsCompositionPreparation.Definition(contract)] };
        await Assert.ThrowsAsync<InvalidOperationException>(() => preparation.PrepareAsync(key, plan, "Daily", Start.AddSeconds(5), default));
        var root = f.Barrier.BeginFrame(f.Clock.Identity, 3);
        using (f.Clock.EnterReplayFrame(f.Clock.Identity.RunId, f.Clock.WorkerGenerationId, root.FrameId))
        {
            Assert.Equal("QuoteUnavailable", (await preparation.PrepareAsync(key, plan, "Daily", Start.AddSeconds(5), default)).Failure!.Code);
            await store.DidNotReceive().CommitAsync(Arg.Any<CompositionPreparation>(), Arg.Any<CancellationToken>());
        }
        root.CompleteAfterDurableEffectsRegistered();
    }

    [NativeFact]
    public async Task ForeignClockAndUnqualifiedEconomicsCannotBecomeReady()
    {
        await using var f = new Fixture(); await f.PrepareAsync(quantity: 1);
        Assert.Throws<ReplayNoCoverageException>(() => f.App);
        Assert.Throws<InvalidOperationException>(() => new ReplayFuturesApplicationServices(f.Catalog, f.Market,
            new(Start, f.Clock.Identity), Date, TimeSpan.FromSeconds(5)));
    }

    [NativeFact]
    public async Task SubscriptionsAreOwnerIdempotentAndCannotReviveRetiredFeed()
    {
        await using var f = new Fixture(); await f.PrepareAsync(); await using var app = f.App;
        await app.StartStreamingFuturesTickDataAsync("ES20261218"); await app.StartStreamingFuturesTickDataAsync("ES20261218");
        Assert.False(app.IsTickDataStreamActive("ES20261218"));
        await f.PublishAsync(); await app.StartAsync(Date); Assert.True(app.IsTickDataStreamActive("ES20261218"));
        await app.StopStreamingFuturesTickDataAsync("ES20261218"); Assert.False(app.IsTickDataStreamActive("ES20261218"));
        await app.StopAsync(Date);
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.StartStreamingFuturesTickDataAsync("ES20261218"));
    }
}
