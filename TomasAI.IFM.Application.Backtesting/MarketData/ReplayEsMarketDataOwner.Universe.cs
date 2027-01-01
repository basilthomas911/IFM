using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Framework.MarketData.DataBento.TickAggregation.Contracts;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

public sealed partial class ReplayEsMarketDataOwner
{
    async static Task<ReplayEsMarketDataOwner> PrepareUniverseAsync(ReplayEsDataset dataset, ReplayTimeProvider clock,
        ReplayCausalBarrier barrier, ReplayCausalWorkRegistry registry, ITickAggregationEventPublisher publisher,
        ITickQuoteBufferPool pool, ITickLiveEventSink liveTickSink, EmulatorLedger ledger, BacktestingEmulatorClock emulatorClock,
        Func<bool> businessReady, TimeSpan maximumQuoteAge, TimeSpan originalPhysicalBudget, CancellationToken token,
        ReplayEsReferencePersistence? references, ReplayEsSubscriptionPersistence? subscriptionPersistence,
        ReplayEsCompositionPersistence? compositionPersistence, TomasAI.IFM.Domain.Trade.Shared.Recovery.ITradeFeedRecoveryStore? tradeRecovery,
        Func<bool>? initializationReady, IReplayNativeServices? primaryNative, ReplayQuoteProjectionSettings? quoteProjection,
        ReplayCalibrationSourceAdmission? calibration, ReplayStageTimings? stageTimings, Func<MarketDataLane, IReplayNativeServices>? nativeLaneFactory,
        ReplayHistoricalServiceBinding? historical,
        Func<TomasAI.IFM.Application.MarketData.TradeStrategySymbols.InstrumentDefinitionRefresh>? referenceRefresh,ReplayReferenceServiceBinding? referenceData)
    {
        registry.RequireBinding(clock, barrier); ledger.VerifyBacktestingClock(emulatorClock); quoteProjection?.Validate();
        if (!ReferenceEquals(clock, emulatorClock.ReplayClock) || publisher is not IReplayTickAggregationEventPublisher { JoinsSourceFrame: true } joined
            || !ReferenceEquals(joined.BusinessClock, clock) || dataset.Version != 2 || dataset.CompanionFutures is not { Count: 2 }
            || clock.GetUtcNow() != dataset.InitialHistoryStartUtc || dataset.InitialHistoryStartUtc >= dataset.BusinessStartUtc
            || dataset.BusinessStartUtc.Offset != TimeSpan.Zero || dataset.BusinessExclusiveEndUtc.Offset != TimeSpan.Zero
            || dataset.BusinessExclusiveEndUtc <= dataset.BusinessStartUtc || maximumQuoteAge <= TimeSpan.Zero)
            throw new InvalidDataException("REPLAY.UNIVERSE.OWNER_CONFIGURATION_INVALID");
        var calendar = new CmeFuturesMarketSessionCalendar();
        if (calendar.GetValueDate(dataset.BusinessStartUtc) != dataset.ValueDate
            || calendar.GetValueDate(dataset.BusinessExclusiveEndUtc.AddTicks(-1)) != dataset.ValueDate)
            throw new ReplayNoCoverageException("SingleValueDateUniverseInterval");
        // Detach every collection used after an await.
        var primary = new ReplayCompanionFuture(dataset.OriginalDefinitions, dataset.Definitions, dataset.OriginalWarmup, dataset.Warmup,
            dataset.MarketArchives.ToArray(), dataset.Contract, dataset.ProviderSymbol, dataset.Instrument, dataset.Publisher, dataset.AdditionalWarmup?.ToArray());
        var companions = dataset.CompanionFutures.Select(value => value with {
            MarketArchives = value.MarketArchives.ToArray(), AdditionalWarmup = value.AdditionalWarmup?.ToArray() }).ToArray();
        dataset = dataset with { CompanionFutures = companions, MarketArchives = primary.MarketArchives, AdditionalWarmup = primary.AdditionalWarmup };
        var inputs = new[] { primary }.Concat(companions).ToArray();
        if (!primary.Contract.StartsWith("ES", StringComparison.Ordinal) || companions.Any(input => !input.Contract.StartsWith("VX", StringComparison.Ordinal))
            || inputs.Select(input => input.Contract).Distinct().Count() != 3)
            throw new InvalidDataException("REPLAY.UNIVERSE.CONTRACT_SET_INVALID");
        NativeMarketDataRuntime? decoder = null; VerifiedReplayArchive? artifact = null; ReplayUniverseEpoch? universe = null;
        var children = new Dictionary<MarketDataLane, IReplayMarketEpoch>();
        var assemblers = new List<ReplayUniversePublicationRoute>();
        ReplayMarketState? market = null; RustMarketDataApi? api = null; IReplaySessionPreparation? preparation = null;
        ReplayEsCommittedSubscriptions? subscriptions = null;
        var router = new TickLiveRouter(new ReplayTickLiveEventPublisher(clock, registry, liveTickSink));
        var projectionAdmission = new ReplayQuoteProjectionAdmission();
        try
        {
            var binary = primaryNative is null ? dataset.NativeLibrary : dataset.ReplayExecutable
                ?? throw new ReplayNoCoverageException("SeparateRustFileReplayProcess");
            artifact = await VerifiedReplayArchive.OpenAsync(binary.Path, binary.Bytes, binary.Sha256, token).ConfigureAwait(false);
            if (primaryNative is null) decoder = new(dataset.NativeLibrary.Path);
            else if (nativeLaneFactory is null) throw new ReplayNoCoverageException("SeparateXcbfReplayProcessFactory");
            children.Add(MarketDataLane.FuturesGlbx, (IReplayMarketEpoch?)primaryNative ?? new NativeReplayEpoch(dataset.NativeLibrary.Path,
                dataset.NativeLibrary.Sha256, clock.WorkerGenerationId, dataset.ValueDate, clock.GetUtcNow(), lane: 1));
            children.Add(MarketDataLane.FuturesXcbf, primaryNative is null ? new NativeReplayEpoch(dataset.NativeLibrary.Path,
                dataset.NativeLibrary.Sha256, clock.WorkerGenerationId, dataset.ValueDate, clock.GetUtcNow(), lane: 2)
                : nativeLaneFactory!(MarketDataLane.FuturesXcbf));
            var models = new List<FuturesContractV3ReadModel>(); var bindings = new List<ReplayContractBinding>();
            var seeds = new List<ReplayWarmupBarArchive>(); var sourceContracts = new List<ReplayUniverseInputContract>();
            var nativeRoutes = new List<ReplayNativeSourceRoute>(); ReplayPreparedDefinitions? esDefinitions = null;
            var prepared = new Dictionary<string, ReplayPreparedDefinitions>(StringComparer.Ordinal);
            foreach (var input in inputs)
            {
                await using var original = await VerifiedReplayArchive.OpenAsync(input.OriginalDefinitions.Path,
                    input.OriginalDefinitions.Bytes, input.OriginalDefinitions.Sha256, token).ConfigureAwait(false);
                prepared.Add(input.Contract, await ReplayDefinitionPreparation.ReadWithProjectionAsync(
                    primaryNative is null ? decoder!.ProjectDefinition : primaryNative.ProjectDefinition,
                    input.Definitions, clock.GetUtcNow(), token).ConfigureAwait(false));
            }
            NativeContractCatalog? catalog = null;
            if (decoder is not null)
            {
                var groups = prepared.Values.SelectMany(value => value.Definitions).GroupBy(row => (row.Dataset,row.PublisherId,row.InstrumentId)).ToArray();
                if (groups.Any(group => group.Select(row => System.Text.Json.JsonSerializer.Serialize(row)).Distinct(StringComparer.Ordinal).Count() != 1))
                    throw new InvalidDataException("REPLAY.UNIVERSE.CONFLICTING_DEFINITIONS");
                var rows = groups.Select(group => group.First()).ToArray();
                var sourceHash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
                    prepared.OrderBy(pair => pair.Key).Select(pair => new { Contract = pair.Key, pair.Value.SourceSha256, pair.Value.PreparedSha256 }))));
                var combined = new ReplayPreparedDefinitions(clock.GetUtcNow(), sourceHash, sourceHash,
                    prepared.Values.Sum(value => value.SourceDefinitions), prepared.Values.Sum(value => value.FutureDefinitions), Array.AsReadOnly(rows));
                catalog = await ReplayDefinitionPreparation.CreateCatalogAsync(decoder, combined, new() {
                    FeedOptions = DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development, "GLBX.MDP3"),
                    Contracts = inputs.Select(input => new DatabentoContractRegistration { DomainContractId = input.Contract,
                        ProviderContractName = input.ProviderSymbol, Dataset = input.Definitions.Dataset, AssetTypeId = AssetTypeId.Futures,
                        OnTheRun = false }).ToArray() }, clock, token).ConfigureAwait(false);
            }
            foreach (var input in inputs)
            {
                var es = input.Contract == primary.Contract; var lane = es ? MarketDataLane.FuturesGlbx : MarketDataLane.FuturesXcbf;
                var datasetName = es ? "GLBX.MDP3" : "XCBF.PITCH";
                if (input.Definitions.Dataset != datasetName || input.Warmup.Dataset != datasetName || input.Warmup.Contract != input.Contract
                    || input.Warmup.Instrument != input.Instrument || input.Warmup.Publisher != input.Publisher || input.Warmup.ProviderSymbol != input.ProviderSymbol
                    || input.OriginalDefinitions.Sha256 != input.Definitions.SourceSha256 || input.OriginalWarmup.Sha256 != input.Warmup.SourceSha256)
                    throw new InvalidDataException("REPLAY.UNIVERSE.SOURCE_IDENTITY_MISMATCH");
                var definitions = prepared[input.Contract];
                var matches = definitions.Definitions.Where(row => row.Dataset == datasetName && row.RawSymbol == input.ProviderSymbol).ToArray();
                if (matches.Length != 1 || matches[0].InstrumentId != input.Instrument || matches[0].PublisherId != input.Publisher)
                    throw new InvalidDataException("REPLAY.UNIVERSE.DEFINITION_MAPPING_MISMATCH");
                var definition = matches[0]; var tick = definition.Summary.MinimumPriceIncrement
                    ?? throw new InvalidDataException("REPLAY.UNIVERSE.NATIVE_TICK_MISSING");
                var model = primaryNative is null ? catalog!.FindFutures(input.Contract) ?? throw new ReplayNoCoverageException("PreparedUniverseFuture:" + input.Contract)
                    : primaryNative.ProjectFuture(definition, input.Contract, null, false, false);
                if (tick <= 0 || model.TickSize != tick / 1_000_000_000m || model.MultiplierValue is not > 0
                    || es && (tick != 250_000_000 || model.MultiplierValue != 50)
                    || !es && input.Warmup.MinimumPriceIncrementNanounits != tick)
                    throw new InvalidDataException($"REPLAY.UNIVERSE.FROZEN_ECONOMICS_MISMATCH:{input.Contract};nativeTick={tick};tick={model.TickSize};multiplier={model.MultiplierValue};seedTick={input.Warmup.MinimumPriceIncrementNanounits}");
                var binding = new ReplayContractBinding(input.Contract, input.Instrument, input.Publisher, lane);
                children[lane].Register(input.Instrument, input.Publisher, input.Contract, tick, es);
                IReplayMarketArchiveDecoder archiveDecoder = (IReplayMarketArchiveDecoder?)primaryNative ?? new NativeReplayArchiveDecoder(decoder!);
                sourceContracts.Add(new(binding, archiveDecoder, datasetName, input.MarketArchives));
                foreach (var source in input.MarketArchives)
                { children[lane].RegisterSource(source.NativeSource, [input.Instrument]); nativeRoutes.Add(new(source.NativeSource, binding, children[lane])); }
                var warmup = await OpenSeeds(input).ConfigureAwait(false);
                models.Add(model); bindings.Add(binding); seeds.Add(warmup); if (es) esDefinitions = definitions;
                var mapping = new TickContractMapping(datasetName, dataset.ValueDate, input.Publisher, input.Instrument, input.Contract, AssetTypeId.Futures);
                var assembler = new ReplayFuturesPublicationSink(clock, barrier, dataset.ValueDate, mapping, publisher, pool, router, businessReady,
                    es && quoteProjection is not null ? new(() => projectionAdmission.IsActive && businessReady() && ledger.CanBufferBacktestingQuoteProjection(emulatorClock)) : null,
                    es ? quoteProjection?.Capacity ?? 1 : (ushort)1, es ? calibration : null, dataset.BusinessStartUtc, stageTimings, registry);
                IReplayPublicationSink business = es ? new BacktestingEmulatorQuoteSink(emulatorClock, barrier, ledger, binding, dataset.ValueDate, assembler) : assembler;
                assemblers.Add(new(binding, assembler, business));
                if (!router.Activate(input.Contract)) throw new InvalidOperationException("REPLAY.UNIVERSE.ROUTE_ALREADY_OWNED");
            }
            var sources = new ReplayUniverseInputSource(sourceContracts);
            universe = new(clock.WorkerGenerationId, nativeRoutes);
            var publication = new ReplayUniversePublicationSink(assemblers);
            market = new(clock, barrier, dataset.ValueDate, bindings, publication);
            var history = await ReplayUniverseHistoryPrimer.PrimeAsync(universe, clock, barrier, market, sources,
                dataset.BusinessStartUtc, originalPhysicalBudget, token).ConfigureAwait(false);
            var application = new ReplayFuturesApplicationServices(models.ToDictionary(model => model.ContractId, StringComparer.Ordinal),
                inputs.ToDictionary(input => input.Contract, input => input.Instrument, StringComparer.Ordinal), market, clock, dataset.ValueDate, maximumQuoteAge,
                children.ToDictionary(pair=>pair.Key==MarketDataLane.FuturesGlbx?"GLBX.MDP3":"XCBF.PITCH",
                    pair=>primaryNative is null?Environment.ProcessId:(pair.Value as IReplayNativeProcessIdentity)?.ProcessId??0,StringComparer.Ordinal),
                datasetName=>primaryNative is null||children[datasetName=="GLBX.MDP3"?MarketDataLane.FuturesGlbx:MarketDataLane.FuturesXcbf]
                    is IReplayNativeProcessIdentity {IsProcessRunning:true});
            foreach (var input in inputs) await AdmitPreparedCoreRouteAsync(application, clock, dataset.ValueDate, input.Contract).ConfigureAwait(false);
            if (references is not null) preparation = new ReplayUniverseSessionPreparation(clock, dataset.ValueDate, models, references.Store, references.Registrations, application.PublishPreparedUniverse);
            var esModel = models.Single(model => model.ContractId == dataset.Contract);
            if (subscriptionPersistence is not null) subscriptions = new(clock, barrier, subscriptionPersistence.Intent, subscriptionPersistence.Plans, application, esModel, businessReady);
            var composition = compositionPersistence is null ? null : new ReplayEsCompositionPreparation(clock, barrier, application,
                compositionPersistence.Preparations, compositionPersistence.Plans, esModel, dataset.ValueDate, businessReady);
            var host = new ReplaySeedHostServices(clock, seeds, calendar, preparation, subscriptions, application, composition, tradeRecovery,
                contractSeedCutoff: contract => !businessReady() && clock.GetUtcNow() == history.ReadyAtUtc ? history.InitializationSeedCutoffs[contract] : null,
                historical: historical?.Api, historyLoader: historical?.Loader, referenceRefresh: referenceRefresh, referenceData: referenceData);
            api = new(application, host, MarketDataRecoveryOwnership.FileReplay);
            var owner = new ReplayEsMarketDataOwner(dataset, clock, barrier, registry, publisher, router, businessReady, decoder, universe, sources, market, publication,
                history, artifact, api, preparation, subscriptions, esDefinitions!, initializationReady ?? (() => false),
                new(application, host, pool, ledger, emulatorClock, references, subscriptionPersistence, compositionPersistence, maximumQuoteAge, quoteProjection, projectionAdmission), calibration, stageTimings);
            owner.RawArchiveReads = new ReplayRawFuturesArchiveReader(sources,clock,barrier,calendar,dataset.Contract,dataset.ValueDate,
                dataset.Instrument,dataset.Publisher,dataset.MarketArchives.Select(archive=>archive.NativeSource).ToArray(),
                dataset.MarketArchives.Min(archive=>archive.CoverageStartUtc),dataset.MarketArchives.Max(archive=>archive.CoverageExclusiveEndUtc),history);
            owner.PreparedUniverseDefinitions = Array.AsReadOnly(prepared.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value).ToArray());
            return owner;
        }
        catch
        {
            foreach (var input in inputs) router.Deactivate(input.Contract);
            if (api is not null) await api.DisposeAsync().ConfigureAwait(false);
            preparation?.Dispose(); subscriptions?.Dispose(); market?.Dispose();
            foreach (var route in assemblers) route.Publication.Dispose();
            if (universe is not null) universe.Dispose(); else foreach (var child in children.Values) child.Dispose();
            if (decoder is not null) await decoder.DisposeAsync().ConfigureAwait(false);
            if (artifact is not null) await artifact.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        async Task<ReplayWarmupBarArchive> OpenSeeds(ReplayCompanionFuture input)
        {
            var archives = new List<ReplayWarmupBarArchive>();
            var dependencies = new[] { new ReplayWarmupDependency(input.OriginalWarmup, input.Warmup) }.Concat(input.AdditionalWarmup ?? []);
            foreach (var item in dependencies)
            {
                if (item.Original.Sha256 != item.Prepared.SourceSha256) throw new InvalidDataException("REPLAY.UNIVERSE.SEED_ORIGIN_MISMATCH");
                await using var verified = await VerifiedReplayArchive.OpenAsync(item.Original.Path, item.Original.Bytes, item.Original.Sha256, token).ConfigureAwait(false);
                archives.Add(await ReplayWarmupBarArchive.OpenAsync(item.Prepared, clock, token).ConfigureAwait(false));
            }
            return archives.Count == 1 ? archives[0] : ReplayWarmupBarArchive.Merge(archives, clock);
        }
    }
}
