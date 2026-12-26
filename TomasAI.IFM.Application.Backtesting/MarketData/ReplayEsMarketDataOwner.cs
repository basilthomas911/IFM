using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Framework.MarketData.DataBento.TickAggregation.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Historical;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

public sealed record ReplayLocalFile(string Path, long Bytes, string Sha256);
public sealed record ReplayWarmupDependency(ReplayLocalFile Original, ReplayWarmupBarSource Prepared);

public sealed record ReplayCompanionFuture(ReplayLocalFile OriginalDefinitions, ReplayDefinitionSource Definitions,
    ReplayLocalFile OriginalWarmup, ReplayWarmupBarSource Warmup, IReadOnlyList<ReplayMbp10Archive> MarketArchives,
    string Contract, string ProviderSymbol, uint Instrument, ushort Publisher, IReadOnlyList<ReplayWarmupDependency>? AdditionalWarmup = null);
public sealed record ReplayHistoricalPackage(string PackageRoot, ReplayHistoricalProviderInput[] Inputs,
    DatabentoHistoricalSeriesProfile[] Profiles);
public sealed record ReplayHistoricalServiceBinding(Func<IMarketDataHistoricalApi> Api, Func<HistoricalDataLoader> Loader);

/// <summary>Run-owned reference persistence and publication, supplied by the
/// worker composition rather than resolved from Development defaults.</summary>
public sealed record ReplayEsReferencePersistence(
    TomasAI.IFM.Application.MarketData.Databento.Resiliency.IMarketDataServiceStateStore Store,
    IDatabentoContractRegistrationRegistry Registrations);

public sealed record ReplayEsSubscriptionPersistence(
    TomasAI.IFM.Application.MarketData.Subscriptions.Persistence.IDurableSubscriptionIntentStore Intent,
    TomasAI.IFM.Application.MarketData.Pricing.ICompositionRoutePlanStore Plans);

public sealed record ReplayEsCompositionPersistence(
    TomasAI.IFM.Application.MarketData.Pricing.ICompositionPreparationStore Preparations,
    TomasAI.IFM.Application.MarketData.Pricing.ICompositionRoutePlanStore Plans);

/// <summary>Backend-frozen local source specification, never an HTTP path input.
/// The bounded single-value-date slice is for the early architecture proof;
/// annual import/paging and policy-history preparation remain separate owners.</summary>
public sealed record ReplayEsDataset(int Version, ReplayLocalFile NativeLibrary, ReplayLocalFile OriginalDefinitions,
    ReplayDefinitionSource Definitions, ReplayLocalFile OriginalWarmup, ReplayWarmupBarSource Warmup,
    IReadOnlyList<ReplayMbp10Archive> MarketArchives, string Contract, string ProviderSymbol, uint Instrument,
    ushort Publisher, DateOnly ValueDate, DateTimeOffset InitialHistoryStartUtc,
    DateTimeOffset BusinessStartUtc, DateTimeOffset BusinessExclusiveEndUtc,
    IReadOnlyList<ReplayWarmupDependency>? AdditionalWarmup = null,
    ReplayLocalFile? EconomicCalendar = null,
    DateTimeOffset? InitializationPublicationStartUtc = null,
    IReadOnlyList<ReplayLocalFile>? AdditionalEconomicCalendars = null,
    ReplayLocalFile? ReplayExecutable = null, IReadOnlyList<ReplayCompanionFuture>? CompanionFutures = null, ReplayHistoricalPackage? Historical = null,
    ReplayReferenceDataPackage? ReferenceData = null);

/// <summary>One provider-free market-data lifetime. Prepares genuine metadata,
/// seed sources and a quiet native book, then feeds the normal publication and
/// emulator boundaries under a single clock/barrier. It does not publish policy
/// history, activate strategy assignments, or claim actor/bootstrap readiness.</summary>
public sealed partial class ReplayEsMarketDataOwner : IAsyncDisposable
{
    // The native owner already acquired the router and prepared this exact
    // dated book. Retain its core route separately from optional consumer
    // leases. This does not start the feed or release any replay/business data.
    internal static Task<bool> AdmitPreparedCoreRouteAsync(ReplayFuturesApplicationServices application,
        ReplayTimeProvider clock, DateOnly valueDate, string contract)
        => application.StartStreamingFuturesTickDataAsync(contract,
            new(nameof(ReplayEsMarketDataOwner), $"{clock.WorkerGenerationId:N}/{valueDate:yyyyMMdd}", contract));

    readonly object sync = new();
    readonly ReplayEsDataset dataset;
    readonly IReplaySessionPreparation? sessionPreparation;
    readonly ReplayEsCommittedSubscriptions? subscriptions;

    /// <summary>Final evidence must read the same store used to realize business intent.</summary>
    public bool UsesSubscriptionIntentStore(TomasAI.IFM.Application.MarketData.Subscriptions.Persistence.IDurableSubscriptionIntentStore candidate)
        => subscriptions?.UsesIntentStore(candidate) == true;
    readonly ReplayTimeProvider clock;
    readonly ReplayCausalBarrier barrier;
    readonly ReplayCausalWorkRegistry registry;
    readonly ITickAggregationEventPublisher publisher;
    readonly ITickLiveRouter router;
    readonly Func<bool> businessReady;
    readonly Func<bool> initializationReady;
    readonly NativeMarketDataRuntime? decoder;
    readonly IReplayMarketEpoch native;
    readonly IReplayMarketInputSource source;
    readonly ReplayMarketState market;
    readonly IReplayApplicationPublicationSink publication;
    readonly ReplayCalibrationSourceAdmission? calibration;
    readonly ReplayInitialHistoryReceipt initialHistory;
    readonly VerifiedReplayArchive library;
    readonly CancellationTokenSource lifetime = new();
    Task<ReplayCompletion>? running;
    Task? initializing;
    Task? disposing;
    public RustMarketDataApi Api { get; }
    public ReplayFuturesApplicationServices ApplicationAdapter => continuationDependencies.Application;
    public ReplaySeedHostServices HostAdapter => continuationDependencies.Host;
    public ReplayRawFuturesArchiveReader? RawArchiveReads { get; private set; }
    public ReplayBusinessScheduler BusinessSchedule { get; }
    public ReplayStageTimings? StageTimings { get; }
    public ulong InitialHistoryInputs => initialHistory.NativeInputs;
    public ReplayPreparedDefinitions PreparedDefinitions { get; }
    public IReadOnlyList<ReplayPreparedDefinitions> PreparedUniverseDefinitions { get; private set; }
    public void BindProductCatalog(TomasAI.IFM.Application.MarketData.Contracts.ITradeStrategySymbolCatalog catalog)
        => continuationDependencies.Application.BindProductCatalog(catalog);
    public void BindDatasetAdmission(TomasAI.IFM.Application.MarketData.Databento.Resiliency.DatasetWorkerAdmissionRegistry registry,
        TomasAI.IFM.Application.MarketData.Databento.Resiliency.DatasetWorkerAdmission identity)
        => continuationDependencies.Application.BindDatasetAdmission(registry, identity);
    public bool HasPendingQuoteProjection=>continuousSession?.HasPendingProjection??publication.HasPendingProjection;
    public ReplayNativeSessionCoverage CaptureCompletedNativeSession()
    {
        lock(sync)
        {
            if (running is not { IsCompletedSuccessfully:true } completed || completed.Result.Stopped ||
                completed.Result.InputFrames <= 0 || completed.Result.EndedAtUtc != dataset.BusinessExclusiveEndUtc ||
                HasPendingQuoteProjection || clock.GetUtcNow() != dataset.BusinessExclusiveEndUtc)
                throw new InvalidOperationException("BACKTEST.SUBSCRIPTIONS.NATIVE_SESSION_NOT_COMPLETED");
            return new(clock.Identity.RunId,clock.Identity.Generation,clock.WorkerGenerationId,dataset.Contract,
                dataset.BusinessStartUtc,dataset.BusinessExclusiveEndUtc,completed.Result.InputFrames,PreparedDefinitions.PreparedSha256,true);
        }
    }

    ReplayEsMarketDataOwner(ReplayEsDataset dataset, ReplayTimeProvider clock, ReplayCausalBarrier barrier,
        ReplayCausalWorkRegistry registry, ITickAggregationEventPublisher publisher, ITickLiveRouter router,
        Func<bool> businessReady, NativeMarketDataRuntime? decoder, IReplayMarketEpoch native,
        IReplayMarketInputSource source, ReplayMarketState market, IReplayApplicationPublicationSink publication,
        ReplayInitialHistoryReceipt initialHistory, VerifiedReplayArchive library, RustMarketDataApi api,
        IReplaySessionPreparation? sessionPreparation, ReplayEsCommittedSubscriptions? subscriptions,
        ReplayPreparedDefinitions definitions, Func<bool> initializationReady, ReplayEsContinuationDependencies continuationDependencies, ReplayCalibrationSourceAdmission? calibration, ReplayStageTimings? stageTimings)
    {
        (this.dataset, this.clock, this.barrier, this.registry, this.publisher, this.router, this.businessReady,
            this.decoder, this.native, this.source, this.market, this.publication, this.initialHistory, this.library, Api)
            = (dataset, clock, barrier, registry, publisher, router, businessReady, decoder, native, source, market,
                publication, initialHistory, library, api);
        StageTimings = stageTimings;
        BusinessSchedule = new(clock, barrier, registry, stageTimings);
        this.sessionPreparation = sessionPreparation;
        this.subscriptions = subscriptions;
        PreparedDefinitions = definitions;
        PreparedUniverseDefinitions = Array.AsReadOnly(new[] { definitions });
        this.initializationReady = initializationReady;
        this.continuationDependencies = continuationDependencies;
        this.calibration = calibration;
    }

    public static async Task<ReplayEsMarketDataOwner> PrepareAsync(ReplayEsDataset dataset, ReplayTimeProvider clock,
        ReplayCausalBarrier barrier, ReplayCausalWorkRegistry registry, ITickAggregationEventPublisher publisher,
        ITickQuoteBufferPool pool, ITickLiveEventSink liveTickSink, EmulatorLedger ledger, BacktestingEmulatorClock emulatorClock,
        Func<bool> businessReady, TimeSpan maximumQuoteAge, TimeSpan originalPhysicalBudget, CancellationToken physicalCancellation,
        ReplayEsReferencePersistence? references = null, ReplayEsSubscriptionPersistence? subscriptionPersistence = null,
        ReplayEsCompositionPersistence? compositionPersistence = null,
        TomasAI.IFM.Domain.Trade.Shared.Recovery.ITradeFeedRecoveryStore? tradeRecovery = null,
        Func<bool>? initializationReady = null, IReplayNativeServices? replayNativeServices = null, ReplayQuoteProjectionSettings? quoteProjection = null, ReplayCalibrationSourceAdmission? calibration = null, ReplayStageTimings? stageTimings = null,
        Func<MarketDataLane, IReplayNativeServices>? nativeLaneFactory = null, ReplayHistoricalServiceBinding? historical = null,
        Func<TomasAI.IFM.Application.MarketData.TradeStrategySymbols.InstrumentDefinitionRefresh>? referenceRefresh = null,
        ReplayReferenceServiceBinding? referenceData = null)
    {
        ArgumentNullException.ThrowIfNull(dataset); ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(registry); ArgumentNullException.ThrowIfNull(publisher);
        ArgumentNullException.ThrowIfNull(pool); ArgumentNullException.ThrowIfNull(liveTickSink);
        ArgumentNullException.ThrowIfNull(ledger); ArgumentNullException.ThrowIfNull(emulatorClock);
        ArgumentNullException.ThrowIfNull(businessReady);
        if (dataset.CompanionFutures is { Count: > 0 })
            return await PrepareUniverseAsync(dataset, clock, barrier, registry, publisher, pool, liveTickSink, ledger, emulatorClock,
                businessReady, maximumQuoteAge, originalPhysicalBudget, physicalCancellation, references, subscriptionPersistence,
                compositionPersistence, tradeRecovery, initializationReady, replayNativeServices, quoteProjection, calibration, stageTimings, nativeLaneFactory, historical, referenceRefresh, referenceData).ConfigureAwait(false);
        registry.RequireBinding(clock, barrier); ledger.VerifyBacktestingClock(emulatorClock);
        quoteProjection?.Validate();
        if (publisher is not IReplayTickAggregationEventPublisher { JoinsSourceFrame: true } joined
            || !ReferenceEquals(joined.BusinessClock, clock))
            throw new ArgumentException("The run requires a joined publisher bound to its exact frame clock.", nameof(publisher));
        var router = new TomasAI.IFM.Framework.MarketData.TickAggregation.TickLiveRouter(new ReplayTickLiveEventPublisher(clock, registry, liveTickSink));
        if (!ReferenceEquals(clock, emulatorClock.ReplayClock) || dataset.Version != 1 || dataset.ValueDate == default
            || dataset.Contract != dataset.Warmup.Contract || dataset.ProviderSymbol != dataset.Warmup.ProviderSymbol
            || dataset.Instrument != dataset.Warmup.Instrument || dataset.Publisher != dataset.Warmup.Publisher
            || dataset.Definitions.Dataset != "GLBX.MDP3" || dataset.Warmup.Dataset != "GLBX.MDP3"
            || dataset.OriginalDefinitions.Sha256 != dataset.Definitions.SourceSha256 || dataset.OriginalWarmup.Sha256 != dataset.Warmup.SourceSha256
            || dataset.InitialHistoryStartUtc != clock.GetUtcNow() || dataset.InitialHistoryStartUtc >= dataset.BusinessStartUtc
            || dataset.BusinessStartUtc >= dataset.BusinessExclusiveEndUtc || dataset.BusinessStartUtc.Offset != TimeSpan.Zero
            || dataset.BusinessExclusiveEndUtc.Offset != TimeSpan.Zero || maximumQuoteAge <= TimeSpan.Zero
            || originalPhysicalBudget <= TimeSpan.Zero || originalPhysicalBudget > TimeSpan.FromMinutes(30))
            throw new ArgumentException("Frozen, matching ES source identities, clocks and a bounded interval are required.", nameof(dataset));
        var calendar = new CmeFuturesMarketSessionCalendar();
        if (calendar.GetValueDate(dataset.BusinessStartUtc) != dataset.ValueDate
            || calendar.GetValueDate(dataset.BusinessExclusiveEndUtc.AddTicks(-1)) != dataset.ValueDate)
            throw new ReplayNoCoverageException("SingleValueDateProofInterval");
        // Copy the caller collection before any asynchronous source operation.
        if (dataset.AdditionalWarmup is { Count: > 7 }) throw new ArgumentException("At most eight total warmup archives are supported.", nameof(dataset));
        dataset = dataset with { MarketArchives = dataset.MarketArchives.ToArray(), AdditionalWarmup = dataset.AdditionalWarmup?.ToArray(),
            AdditionalEconomicCalendars = dataset.AdditionalEconomicCalendars?.ToArray() };
        VerifiedReplayArchive? library = null; NativeMarketDataRuntime? decoder = null; IReplayMarketEpoch? native = null;
        ReplayMarketState? market = null; ReplayFuturesPublicationSink? publication = null; RustMarketDataApi? api = null;
        var routeOwned = false;
        var projectionAdmission=new ReplayQuoteProjectionAdmission();
        ReplayEsSessionPreparation? sessionPreparation = null;
        ReplayEsCommittedSubscriptions? subscriptions = null;
        try
        {
            var nativeArtifact = replayNativeServices is null ? dataset.NativeLibrary
                : dataset.ReplayExecutable ?? throw new ReplayNoCoverageException("SeparateRustFileReplayProcess");
            library = await VerifiedReplayArchive.OpenAsync(nativeArtifact.Path, nativeArtifact.Bytes,
                nativeArtifact.Sha256, physicalCancellation).ConfigureAwait(false);
            if (replayNativeServices is null) decoder = new(dataset.NativeLibrary.Path);
            await using var originalDefinitions = await VerifiedReplayArchive.OpenAsync(dataset.OriginalDefinitions.Path,
                dataset.OriginalDefinitions.Bytes, dataset.OriginalDefinitions.Sha256, physicalCancellation).ConfigureAwait(false);
            var definitions = replayNativeServices is null
                ? await ReplayDefinitionPreparation.ReadAsync(decoder!, dataset.Definitions, clock.GetUtcNow(), physicalCancellation).ConfigureAwait(false)
                : await ReplayDefinitionPreparation.ReadWithProjectionAsync(replayNativeServices.ProjectDefinition, dataset.Definitions, clock.GetUtcNow(), physicalCancellation).ConfigureAwait(false);
            NativeContractCatalog? catalog = null;
            TomasAI.IFM.Domain.MarketData.Shared.ViewModels.FuturesContractV3ReadModel model;
            long tick;
            if (replayNativeServices is null)
            {
                catalog = await ReplayDefinitionPreparation.CreateCatalogAsync(decoder!, definitions, new()
                {
                    FeedOptions = DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development, "GLBX.MDP3"),
                    Contracts = [new DatabentoContractRegistration { DomainContractId = dataset.Contract,
                        ProviderContractName = dataset.ProviderSymbol, Dataset = "GLBX.MDP3", AssetTypeId = AssetTypeId.Futures, OnTheRun = true }]
                }, clock, physicalCancellation).ConfigureAwait(false);
                model = catalog.FindFutures(dataset.Contract) ?? throw new ReplayNoCoverageException("PreparedEsContract");
                var definition = catalog.Definitions[dataset.Contract];
                if (definition.Instrument != dataset.Instrument || definition.Publisher != dataset.Publisher)
                    throw new InvalidDataException("REPLAY.OWNER.CONTRACT_IDENTITY_MISMATCH");
                tick = definition.Tick ?? throw new InvalidDataException("REPLAY.OWNER.MISSING_NATIVE_TICK");
            }
            else
            {
                var matches = definitions.Definitions.Where(row => row.Dataset == "GLBX.MDP3" && row.RawSymbol == dataset.ProviderSymbol).Take(2).ToArray();
                if (matches.Length != 1 || matches[0].InstrumentId != dataset.Instrument || matches[0].PublisherId != dataset.Publisher)
                    throw new InvalidDataException("REPLAY.OWNER.CONTRACT_IDENTITY_MISMATCH");
                var definition = matches[0];
                tick = definition.Summary.MinimumPriceIncrement ?? throw new InvalidDataException("REPLAY.OWNER.MISSING_NATIVE_TICK");
                model = replayNativeServices.ProjectFuture(definition, dataset.Contract, null, true, false);
            }
            if (tick != 250_000_000 || model.MultiplierValue != 50 || model.TickSize != .25m)
                throw new InvalidDataException("REPLAY.OWNER.CONTRACT_ECONOMICS_OR_IDENTITY_MISMATCH");
            await using var originalWarmup = await VerifiedReplayArchive.OpenAsync(dataset.OriginalWarmup.Path,
                dataset.OriginalWarmup.Bytes, dataset.OriginalWarmup.Sha256, physicalCancellation).ConfigureAwait(false);
            var warmup = await ReplayWarmupBarArchive.OpenAsync(dataset.Warmup, clock, physicalCancellation).ConfigureAwait(false);
            if (dataset.AdditionalWarmup is { Count: > 0 } dependencies)
            {
                List<ReplayWarmupBarArchive> seeds = [warmup];
                foreach (var dependency in dependencies)
                {
                    if (dependency.Original.Sha256 != dependency.Prepared.SourceSha256)
                        throw new InvalidDataException("REPLAY.WARMUP_DEPENDENCY_ORIGIN_MISMATCH");
                    await using var verified = await VerifiedReplayArchive.OpenAsync(dependency.Original.Path,
                        dependency.Original.Bytes, dependency.Original.Sha256, physicalCancellation).ConfigureAwait(false);
                    seeds.Add(await ReplayWarmupBarArchive.OpenAsync(dependency.Prepared, clock, physicalCancellation).ConfigureAwait(false));
                }
                warmup = ReplayWarmupBarArchive.Merge(seeds, clock);
            }
            native = replayNativeServices ?? (IReplayMarketEpoch)new NativeReplayEpoch(dataset.NativeLibrary.Path, dataset.NativeLibrary.Sha256, clock.WorkerGenerationId, dataset.ValueDate, clock.GetUtcNow());
            native.Register(dataset.Instrument, dataset.Publisher, dataset.Contract, tick, true);
            var source = new ReplayMbp10ArchiveSource(replayNativeServices ?? (IReplayMarketArchiveDecoder)new NativeReplayArchiveDecoder(decoder!), "GLBX.MDP3", dataset.Instrument, dataset.Publisher, dataset.MarketArchives);
            foreach (var binding in source.SourceBindings) native.RegisterSource(binding.Value, [dataset.Instrument]);
            var contract = new ReplayContractBinding(dataset.Contract, dataset.Instrument, dataset.Publisher, MarketDataLane.FuturesGlbx);
            // This is the route's value-date epoch, as in NativeEpochResources;
            // original definition event/receive timestamps stay in its evidence.
            var mapping = new TickContractMapping("GLBX.MDP3", dataset.ValueDate,
                dataset.Publisher, dataset.Instrument, dataset.Contract, AssetTypeId.Futures);
            publication = new(clock, barrier, dataset.ValueDate, mapping, publisher, pool, router, businessReady,
                quoteProjection is null?null:new(()=>projectionAdmission.IsActive&&businessReady()&&ledger.CanBufferBacktestingQuoteProjection(emulatorClock)),quoteProjection?.Capacity??1, calibration, dataset.BusinessStartUtc, stageTimings, registry);
            var execution = new BacktestingEmulatorQuoteSink(emulatorClock, barrier, ledger, contract, dataset.ValueDate, publication);
            market = new(clock, barrier, dataset.ValueDate, [contract], execution);
            if (!router.Activate(dataset.Contract)) throw new InvalidOperationException("REPLAY.OWNER.ROUTE_ALREADY_OWNED");
            routeOwned = true;
            var initial = await ReplayInitialHistoryPrimer.PrimeAsync(native, clock, barrier, market, source.SourceBindings,
                source.ReadRange(dataset.InitialHistoryStartUtc, dataset.BusinessStartUtc, originalPhysicalBudget),
                dataset.BusinessStartUtc, originalPhysicalBudget, physicalCancellation, dataset.InitializationPublicationStartUtc).ConfigureAwait(false);
            var application = catalog is not null ? new ReplayFuturesApplicationServices(catalog, market, clock, dataset.ValueDate, maximumQuoteAge)
                : new ReplayFuturesApplicationServices(new Dictionary<string, TomasAI.IFM.Domain.MarketData.Shared.ViewModels.FuturesContractV3ReadModel> { [dataset.Contract] = model },
                    new Dictionary<string, uint> { [dataset.Contract] = dataset.Instrument }, market, clock, dataset.ValueDate, maximumQuoteAge,
                    new Dictionary<string,int>{{"GLBX.MDP3",(replayNativeServices as IReplayNativeProcessIdentity)?.ProcessId??0}});
            await AdmitPreparedCoreRouteAsync(application, clock, dataset.ValueDate, dataset.Contract).ConfigureAwait(false);
            if (references is not null)
                sessionPreparation = new(clock, dataset.ValueDate, model, references.Store, references.Registrations);
            if (subscriptionPersistence is not null)
                subscriptions = new(clock, barrier, subscriptionPersistence.Intent, subscriptionPersistence.Plans, application, model, businessReady);
            var composition = compositionPersistence is null ? null : new ReplayEsCompositionPreparation(clock, barrier, application,
                compositionPersistence.Preparations, compositionPersistence.Plans, model, dataset.ValueDate, businessReady);
            var hostServices = new ReplaySeedHostServices(clock, [warmup], calendar, sessionPreparation, subscriptions, application, composition, tradeRecovery,
                () => !businessReady() && clock.GetUtcNow() == initial.ReadyAtUtc ? initial.InitializationSeedCutoffUtc : null,
                historical: historical?.Api, historyLoader: historical?.Loader, referenceRefresh: referenceRefresh, referenceData: referenceData);
            api = new(application, hostServices, MarketDataRecoveryOwnership.FileReplay);
            // Leave feed lifecycle authority with the normal typed startup path.
            // Preparing a private native book must not silently start the API feed.
            return new(dataset, clock, barrier, registry, publisher, router, businessReady, decoder, native, source,
                market, publication, initial, library, api, sessionPreparation, subscriptions, definitions, initializationReady ?? (() => false),
                new(application,hostServices,pool,ledger,emulatorClock,references,subscriptionPersistence,compositionPersistence,maximumQuoteAge,quoteProjection,projectionAdmission), calibration, stageTimings);
        }
        catch
        {
            if (routeOwned) router.Deactivate(dataset.Contract);
            if (api is not null) await api.DisposeAsync().ConfigureAwait(false);
            sessionPreparation?.Dispose();
            subscriptions?.Dispose();
            market?.Dispose(); publication?.Dispose(); native?.Dispose();
            if (decoder is not null) await decoder.DisposeAsync().ConfigureAwait(false);
            if (library is not null) await library.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public Task<ReplayCompletion> RunAsync(TimeSpan physicalStallBudget, TimeSpan sourceReadBudget, CancellationToken physicalCancellation,
        CancellationToken stopAdmission = default)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposing is not null, this);
            if (running is not null || continuousRun is not null) throw new InvalidOperationException("REPLAY.OWNER.ALREADY_STARTED");
            if (!businessReady() || !publisher.IsRunning || !router.IsActive(dataset.Contract) || !Api.IsDatabentoFeedUp())
                throw new InvalidOperationException("REPLAY.OWNER.BUSINESS_NOT_READY");
            if (initializing is { IsCompletedSuccessfully: false })
                throw new InvalidOperationException("REPLAY.OWNER.INITIALIZATION_NOT_JOINED");
            return running = RunCoreAsync(physicalStallBudget, sourceReadBudget, physicalCancellation, stopAdmission);
        }
    }
    /// <summary>Promotes the retained genuine last-trade suffix once, after
    /// indicator attachment and before business release. Native state and broker
    /// liquidity are not reapplied; original provider times and VWAP are retained.</summary>
    public Task PublishInitializationAsync(ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation)
    {
        lock (sync)
        {
            if (disposing is not null || running is not null) throw new InvalidOperationException("REPLAY.OWNER.INITIALIZATION_PHASE_ENDED");
            frame.RequireOwner(barrier);
            if (clock.ReplayFrameId != frame.FrameId || businessReady() || !initializationReady() || !publisher.IsRunning)
                throw new InvalidOperationException("REPLAY.OWNER.INITIALIZATION_NOT_READY");
            return initializing ??= InitializeCoreAsync(frame, physicalCancellation);
        }
    }
    async Task InitializeCoreAsync(ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, physicalCancellation);
        try
        {
            foreach (var value in initialHistory.InitializationView(native, clock))
                await publication.DispatchInitializationAsync(value, clock.Identity, frame, initializationReady, stop.Token).ConfigureAwait(false);
            await publication.FlushProjectionAsync(frame,stop.Token).ConfigureAwait(false);
        }
        catch { barrier.Fence(); native.StopAdmission(); throw; }
    }

    async Task<ReplayCompletion> RunCoreAsync(TimeSpan stallBudget, TimeSpan readBudget, CancellationToken physicalCancellation, CancellationToken stopAdmission)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, physicalCancellation);
        registry.RequireFrames();
        continuationDependencies.ProjectionAdmission.Admit();
        var dispatcher = new NativeReplayFrameDispatcher(clock, barrier, native, market, source.SourceBindings,
            (_, frame, token) => BusinessSchedule.DispatchDueAsync(frame, token), registry, initialHistory, publication, StageTimings, RawArchiveReads is { } rawReads ? rawReads.ObserveApplied : null);
        var coordinator = new ReplayCoordinator<ReplayMarketFrame>(clock.Identity, clock, barrier, dispatcher, stallBudget, registry, StageTimings);
        return await coordinator.RunAsync(source.ReadRange(dataset.BusinessStartUtc, dataset.BusinessExclusiveEndUtc, readBudget),
            dataset.BusinessExclusiveEndUtc, stop.Token, stopAdmission).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync() { lock (sync) return new(disposing ??= DisposeCoreAsync()); }
    async Task DisposeCoreAsync()
    {
        continuationDependencies.ProjectionAdmission.Retire();
        lifetime.Cancel();
        if (initializing is { } initialization)
        {
            try { await initialization.WaitAsync(TimeSpan.FromSeconds(20), TimeProvider.System, CancellationToken.None).ConfigureAwait(false); }
            catch when (initialization.IsCompleted) { }
        }
        if (running is { } pending)
        {
            try { await pending.WaitAsync(TimeSpan.FromSeconds(20), TimeProvider.System, CancellationToken.None).ConfigureAwait(false); }
            catch when (pending.IsCompleted) { } // Failed/cancelled replay is joined, never resumed.
        }
        if(continuousRun is{} range)
        {
            try{await range.WaitAsync(TimeSpan.FromSeconds(20),TimeProvider.System,CancellationToken.None).ConfigureAwait(false);}
            catch when(range.IsCompleted){}
        }
        foreach (var contract in new[] { dataset.Contract }.Concat(dataset.CompanionFutures?.Select(companion => companion.Contract) ?? []))
            router.Deactivate(contract);
        BusinessSchedule.Dispose();
        await Api.DisposeAsync().ConfigureAwait(false);
        if(continuousSession is not null)await continuousSession.DisposeAsync().ConfigureAwait(false);
        publication.Dispose(); native.Dispose();
        sessionPreparation?.Dispose();
        subscriptions?.Dispose();
        if (decoder is not null) await decoder.DisposeAsync().ConfigureAwait(false);
        await library.DisposeAsync().ConfigureAwait(false); lifetime.Dispose();
    }
}
