using TomasAI.IFM.Application.Api.Server.Core.Development.Verification;
using TomasAI.IFM.Application.Api.Server.Core.MarketData.Imports;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using System.Collections.Concurrent;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.FinancialModelingPrep;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Application.MarketData.MarketOutlook;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.ConfigurationDb.Schema;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesRsiSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Analytics.MarketOutlookSnapshot.Model.Processing;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.Application;

/// <summary>
/// API-hosted adapters for the activities sequenced by the Application event actor. Lifecycle
/// mutations are submitted through typed actor APIs; this adapter never starts a native feed directly.
/// </summary>
public sealed class ApiApplicationStartupActivities(
    IFuturesMarketSessionAuthority marketSessionAuthority,
    IFmpMarketDataImportCoordinator referenceImportCoordinator,
    IMarketDataFeedCommandApi marketDataFeedCommandApi,
    IMarketDataFeedQueryApi marketDataFeedQueryApi,
    IMarketDataAnalyticsCommandApi analyticsCommandApi,
    IHistoricalDataLoaderStore historicalDataLoaderStore,
    IDbContextFactory dbContextFactory,
    TomasAI.IFM.Application.MarketData.Contracts.IMarketDataApi marketDataApi,
    IMarketOutlookUpdateWriter marketOutlookWriter,
    IMarketOutlookOperations marketOutlookOperations,
    IMarketOutlookHotCache marketOutlookCache,
    HistoricalAnalyticsWarmupOptions historicalWarmupOptions,
    FmpImportScheduleOptions fmpImportScheduleOptions,
    ApplicationStartupOptions options,
    TimeProvider timeProvider,
    ILogger<ApiApplicationStartupActivities> logger,
    IParameterSetsApi? parameterSetsApi = null,
    IParameterRuntimeSnapshot? parameterRuntime = null,
    TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.IRsiHistoricalPilotStartup? rsiPilot = null,
    IMarketSessionCalendar? marketSessionCalendar = null,
    IActorService? actorService = null,
    ConfigurationSchemaDb? configurationSchema = null,
    FourHourDatabentoSeedReplay? liveSeedReplay = null,
    StoredSessionIndicatorWarmup? storedIndicatorWarmup = null,
    ApplicationBusinessServices? businessServices = null,
    TomasAI.IFM.Shared.Time.PhysicalTime? physicalTime = null,
    RequiredFuturesContractSet? requiredContracts = null,
    IEnumerable<IApplicationStartupPreparation>? preparations = null,
    ApplicationAnalyticsScope? analyticsScope = null,
    TomasAI.IFM.Application.Api.Server.Core.HostedServices.EmaRegimeWarmupService? emaWarmup = null,
    IEnumerable<IApplicationOperationalPreparation>? operationalPreparations = null,
    TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy? workload = null) : IApplicationStartupActivities, TomasAI.IFM.Application.MarketData.IMarketSessionAnalyticsInitializer
{
    readonly TimeProvider physicalClock = PhysicalClock(physicalTime);
    static TimeProvider PhysicalClock(TomasAI.IFM.Shared.Time.PhysicalTime? time)
    {
        var provider = time?.Provider ?? TimeProvider.System;
        if (provider is TomasAI.IFM.Shared.Time.IMessageClockIdentity)
            throw new ArgumentException("Startup readiness supervision requires an independent physical clock.", nameof(time));
        return provider;
    }
    readonly ConcurrentDictionary<DateOnly, FuturesContractV3ReadModel[]> contractsByValueDate = new();
    readonly ConcurrentDictionary<DateOnly, Lazy<Task<ApplicationStartupActivityOutcome>>> replayWarmups = new();
    readonly SemaphoreSlim sessionAnalyticsGate = new(1, 1);
    DateOnly? initializedAnalyticsDate;

    public async ValueTask<ApplicationStartupActivityOutcome> ApplyParameterSetsAsync(ApplicationStartupContext context, CancellationToken cancellationToken)
    {
        if (parameterSetsApi is null) throw new InvalidOperationException("Parameter Sets API is unavailable.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken); deadline.CancelAfter(options.ParticipantTimeout);
        if (configurationSchema is not null)
            await configurationSchema.CreateAsync(["parameter_registry"], deadline.Token).ConfigureAwait(false);
        await ParameterSets.FuturesItiSignalDefaultParameterSet.EnsureAsync(parameterSetsApi, deadline.Token);
        if (analyticsScope is null && (workload??TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.Full).IncludesOptions)
        {
            await ParameterSets.OptionVolatilityDefaultParameterSets.EnsureAsync(parameterSetsApi, deadline.Token);
            await ParameterSets.OptionSpreadStrategyDefaultParameterSets.EnsureAsync(parameterSetsApi, deadline.Token);
        }
        else analyticsScope?.RequireClock(timeProvider);
        if (parameterRuntime is not { Enabled: true }) return ApplicationStartupActivityOutcome.AlreadySatisfied;
        var applied = await parameterSetsApi.ApplyStartupAsync(new() { CommandId = context.ProcessBootId, RunId = context.ProcessBootId }, deadline.Token);
        if (!applied.Success) throw new InvalidOperationException(applied.ErrorMessage);
        var selected = await parameterSetsApi.StartupRunAsync(context.ProcessBootId, deadline.Token);
        if (!selected.Success) throw new InvalidOperationException(selected.ErrorMessage);
        var run = selected.Value ?? throw new InvalidOperationException("Applied parameter generation is unavailable.");
        parameterRuntime.Apply(run);
        logger.LogInformation("{Component}.{Method} "+"Parameter generation applied. RunId={RunId}; Fingerprint={Fingerprint}; Assignments={Assignments}",nameof(ApiApplicationStartupActivities),nameof(ApplyParameterSetsAsync),run.RunId,run.Plan.Fingerprint,run.Scopes.Length);
        return ApplicationStartupActivityOutcome.Started;
    }

    public async ValueTask<ApplicationStartupActivityOutcome> ResolveAuthorityAsync(
        ApplicationStartupContext context,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var session = marketSessionAuthority.Current;
        if (!session.IsValid)
            throw new InvalidOperationException("The authoritative futures market session is invalid.");
        if (session.OperationalValueDate != context.ValueDate)
            throw new InvalidOperationException(
                $"Startup value date {context.ValueDate:yyyy-MM-dd} does not match authority {session.OperationalValueDate:yyyy-MM-dd}.");
        if (businessServices is not null) await businessServices.PrepareAsync(cancellationToken).ConfigureAwait(false);
        foreach (var preparation in preparations ?? [])
            await preparation.PrepareAsync(context, cancellationToken).ConfigureAwait(false);
        return ApplicationStartupActivityOutcome.AlreadySatisfied;
    }

    public async ValueTask<ApplicationStartupActivityOutcome> ReconcileReferenceDataAsync(
        ApplicationStartupContext context,
        CancellationToken cancellationToken)
    {
        var fromInclusive = context.ValueDate.AddDays(-fmpImportScheduleOptions.LookbackDays);
        var toInclusive = context.ValueDate.AddDays(fmpImportScheduleOptions.ForwardDays);
        var result = await referenceImportCoordinator.ImportAsync(
            new(
                fromInclusive,
                toInclusive,
                IncludeTreasury: false,
                CountryCodes: fmpImportScheduleOptions.CountryCodes),
            cancellationToken).ConfigureAwait(false);
        return result.RejectedSubmissions == 0
            ? ApplicationStartupActivityOutcome.Started
            : ApplicationStartupActivityOutcome.Degraded;
    }

    public async ValueTask<ApplicationStartupActivityOutcome> ReconcileCurrentContractsAsync(
        ApplicationStartupContext context,
        CancellationToken cancellationToken)
    {
        await CaptureCurrentContractsAsync(context.ValueDate, cancellationToken).ConfigureAwait(false);
        return ApplicationStartupActivityOutcome.Started;
    }

    async Task CaptureCurrentContractsAsync(DateOnly valueDate, CancellationToken cancellationToken)
    {
        var contracts = await marketDataApi.PrepareSessionAsync(valueDate, cancellationToken).ConfigureAwait(false);
        (requiredContracts ?? ((workload ?? TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.Full).IncludesVx
            ? RequiredFuturesContractSet.EsAndVx : RequiredFuturesContractSet.LiveEsOnly)).Require(contracts, timeProvider);

        contractsByValueDate[valueDate] = contracts;
    }

    public async ValueTask<ApplicationStartupActivityOutcome> StartMarketDataAsync(
        ApplicationStartupContext context,
        CancellationToken cancellationToken)
    {
        if (marketSessionAuthority.Current.ActiveValueDate is null)
        {
            logger.LogInformation(
                "{Component}.{Method} "+"Futures market is closed; live feed health is inactive and core services remain ready.",nameof(ApiApplicationStartupActivities),nameof(StartMarketDataAsync));
            return ApplicationStartupActivityOutcome.ScheduledStopped;
        }

        var runtimeStatus = await marketDataFeedQueryApi.GetRuntimeStatusAsync().ConfigureAwait(false);
        if (!runtimeStatus.Success || runtimeStatus.Value is null || !runtimeStatus.Value.IsValid)
            throw new InvalidOperationException(
                $"Market Data runtime status could not be qualified ({runtimeStatus.ErrorCode}): {runtimeStatus.ErrorMessage}");

        var nativeUp = marketDataApi.IsDatabentoFeedUp();
        if (runtimeStatus.Value.IsRunning
            && runtimeStatus.Value.ActiveValueDate == context.ValueDate)
        {
            if (nativeUp)
            {
                if (!contractsByValueDate.TryGetValue(context.ValueDate, out var activeContracts))
                    throw new InvalidOperationException("Qualified current contracts are unavailable.");
                await Task.WhenAll(activeContracts.Select(contract => RequireAcceptedAsync(
                    marketDataFeedCommandApi.StartFuturesTickDataStreamingAsync(
                        contract, context.ValueDate, false),
                    $"Tick route {contract.ContractId}"))).ConfigureAwait(false);
                await RequireAcceptedAsync(marketDataFeedCommandApi.StartFuturesBarDataStreamingAsync(activeContracts, context.ValueDate), "Chart bars").ConfigureAwait(false);
                return ApplicationStartupActivityOutcome.AlreadySatisfied;
            }
            throw new InvalidOperationException(
                "Market Data is marked running for the requested value date, but Databento is not up.");
        }

        if (!runtimeStatus.Value.IsRunning && nativeUp)
            throw new InvalidOperationException(
                "Databento is up while the application-owned Market Data runtime is marked stopped; refusing to create a duplicate generation.");

        if (runtimeStatus.Value.IsRunning
            && runtimeStatus.Value.ActiveValueDate is { } previousValueDate
            && previousValueDate != context.ValueDate)
        {
            var stopped = await marketDataFeedCommandApi.StopMarketDataFeedAsync(previousValueDate)
                .ConfigureAwait(false);
            if (!stopped.Success)
                throw new InvalidOperationException(
                    $"Previous Market Data value date {previousValueDate:yyyy-MM-dd} could not be fenced "
                    + $"({stopped.ErrorCode}): {stopped.ErrorMessage}");
            await WaitForMarketDataStateAsync(
                expectedRunning: false,
                expectedValueDate: null,
                "stop/fence",
                cancellationToken).ConfigureAwait(false);
        }

        var accepted = await marketDataFeedCommandApi.StartMarketDataFeedAsync()
            .ConfigureAwait(false);
        if (!accepted.Success)
            throw new InvalidOperationException(
                $"Market Data start command was rejected ({accepted.ErrorCode}): {accepted.ErrorMessage}");

        await WaitForMarketDataStateAsync(
            expectedRunning: true,
            expectedValueDate: context.ValueDate,
            "start",
            cancellationToken).ConfigureAwait(false);
        return ApplicationStartupActivityOutcome.Started;
    }

    public async ValueTask<ApplicationStartupActivityOutcome> WarmHistoricalAnalyticsAsync(
        ApplicationStartupContext context,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var es = RequiredEsContract(context.ValueDate);
        if (analyticsScope is not null)
        {
            analyticsScope.RequireClock(timeProvider);
            return await replayWarmups.GetOrAdd(context.ValueDate, _ => new(() => WarmReplayHistoricalAsync(context, cancellationToken)))
                .Value.ConfigureAwait(false);
        }
        return await WarmLiveHistoricalAsync(context, es, cancellationToken).ConfigureAwait(false);
    }

    async Task<ApplicationStartupActivityOutcome> WarmReplayHistoricalAsync(ApplicationStartupContext context, CancellationToken cancellationToken)
    {
            var es = RequiredEsContract(context.ValueDate);
            if (storedIndicatorWarmup is null) throw new InvalidOperationException("BACKTEST.INDICATOR_PREPARATION_REQUIRED");
            await WaitForMarketDataStateAsync(true, context.ValueDate, "historical indicator preparation", cancellationToken).ConfigureAwait(false);
            if (emaWarmup is null) throw new InvalidOperationException("BACKTEST.EMA_PREPARATION_REQUIRED");
            foreach (var horizon in analyticsScope!.Horizons)
                if (!await emaWarmup.RestoreOrSeedAsync(es.ContractId, horizon, cancellationToken).ConfigureAwait(false))
                    throw new InvalidOperationException("BACKTEST.REQUIRED_EMA_SEED_NOT_READY");
            if (!await storedIndicatorWarmup.WarmAsync(context.ValueDate, cancellationToken).ConfigureAwait(false))
                throw new InvalidOperationException("BACKTEST.REQUIRED_INDICATOR_SEEDS_NOT_READY");
            return ApplicationStartupActivityOutcome.Started;
    }

    async Task<ApplicationStartupActivityOutcome> WarmLiveHistoricalAsync(ApplicationStartupContext context,
        FuturesContractV3ReadModel es, CancellationToken cancellationToken)
    {
        var warmupRequired = HistoricalWarmupRequired();
        if (warmupRequired)
            await HydrateCurrentMarketOutlookAsync(
                    es.ContractId, context.ValueDate, context.CommandId, cancellationToken)
                .ConfigureAwait(false);
        var accepted = await analyticsCommandApi.EnsureHistoricalAnalyticsWarmupAsync(
            context.ValueDate,
            es.ContractId,
            context.ProcessBootId,
            context.CommandId).ConfigureAwait(false);
        if (!accepted.Success)
            throw new InvalidOperationException(
                $"Historical Analytics warm-up was rejected ({accepted.ErrorCode}): {accepted.ErrorMessage}");
        if (accepted.Value == Guid.Empty)
            throw new InvalidOperationException(
                "Historical Analytics warm-up was accepted without an attempt identity.");

        await WaitForHistoricalAnalyticsWarmupAsync(accepted.Value, cancellationToken)
            .ConfigureAwait(false);
        if (warmupRequired)
            await RequireWarmDailyMarketOutlookAsync(es.ContractId, context.ValueDate, cancellationToken)
                .ConfigureAwait(false);
        return ApplicationStartupActivityOutcome.Started;
    }

    async Task HydrateCurrentMarketOutlookAsync(
        string contractId,
        DateOnly valueDate,
        Guid commandId,
        CancellationToken cancellationToken)
    {
        var snapshot = await dbContextFactory.MarketDataDb.GetMarketOutlookSnapshotAsync(
            contractId,
            valueDate,
            cancellationToken).ConfigureAwait(false);
        if (snapshot is null || snapshot.ValueDate != valueDate)
            return;

        var entityId = new MarketOutlookEntityId(contractId, valueDate);
        marketOutlookWriter.Submit(new HydrateMarketOutlookUpdate
        {
            UpdateId = Guid.NewGuid(),
            EntityId = entityId,
            ReceivedAtUtc = timeProvider.GetUtcNow().UtcDateTime,
            MarketDataAsOfUtc = snapshot.MarketDataAsOfUtc,
            CommandId = commandId,
            AggregateId = entityId.Format(),
            EventSource = nameof(ApiApplicationStartupActivities),
            Snapshot = snapshot
        });
    }

    public async ValueTask<ApplicationStartupActivityOutcome> StartRealtimeAnalyticsAsync(
        ApplicationStartupContext context,
        CancellationToken cancellationToken)
    {
        if (marketSessionAuthority.Current.ActiveValueDate is null)
            return ApplicationStartupActivityOutcome.ScheduledStopped;

        // The normal plan allows historical and realtime preparation to overlap.
        // File replay must finish its shared seed work before releasing the
        // retained genuine initialization tick; otherwise that tick can freeze
        // a missing ATR/EMA into its durable source journal.
        if (analyticsScope is not null)
            await WarmHistoricalAnalyticsAsync(context, cancellationToken).ConfigureAwait(false);
        await InitializeAsync(context.ValueDate, cancellationToken).ConfigureAwait(false);
        foreach (var preparation in operationalPreparations ?? [])
            await preparation.PrepareAsync(context, cancellationToken).ConfigureAwait(false);
        await WaitForInitializedIndicatorsAsync(RequiredEsContract(context.ValueDate).ContractId,
            context.ValueDate, cancellationToken).ConfigureAwait(false);
        return ApplicationStartupActivityOutcome.Started;
    }

    /// <summary>Attaches and seeds each trading date once. Feed startup must not wait for observations that the feed itself supplies.</summary>
    public async Task InitializeAsync(DateOnly valueDate, CancellationToken cancellationToken)
    {
        await sessionAnalyticsGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (initializedAnalyticsDate == valueDate
                && marketOutlookCache.TryGetInputs(new MarketOutlookEntityId(RequiredEsContract(valueDate).ContractId, valueDate), out var current)
                && SessionIndicatorReadiness.IsReady(current, RequiredEsContract(valueDate).ContractId, valueDate)) return;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromMinutes(5));
            if (!contractsByValueDate.ContainsKey(valueDate))
                await CaptureCurrentContractsAsync(valueDate, deadline.Token).ConfigureAwait(false);
            await InitializeSessionIndicatorsAsync(valueDate, deadline.Token).ConfigureAwait(false);
            var contractId = RequiredEsContract(valueDate).ContractId;
            initializedAnalyticsDate = valueDate;
            logger.LogInformation("Session indicator processors attached and seed submitted; operational readiness is checked separately. MethodName={MethodName} ValueDate={ValueDate} ContractId={ContractId} Indicators={Indicators}",
                nameof(InitializeAsync), valueDate, contractId, "ADX,ATR,MACD,RSI,TDI");
        }
        finally { sessionAnalyticsGate.Release(); }
    }

    async Task InitializeSessionIndicatorsAsync(DateOnly valueDate, CancellationToken cancellationToken)
    {
        var es = RequiredEsContract(valueDate);
        var activations = FuturesIntradaySignalActivationProfile.Create(
            es.ContractId,
            valueDate);
        cancellationToken.ThrowIfCancellationRequested();
        FuturesTradeSessionBarReadModel[] liveSeedBars = [];
        if (storedIndicatorWarmup is not null || liveSeedReplay is not null)
        {
            try
            {
                if (storedIndicatorWarmup is not null)
                    liveSeedBars = await storedIndicatorWarmup.ReadFiveMinuteSeedAsync(es.ContractId, cancellationToken)
                        .ConfigureAwait(false);
                else if (liveSeedReplay is not null)
                    liveSeedBars = await liveSeedReplay.ReadAsync(es.ContractId, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "{Component}.{Method} Five-minute seed acquisition failed for {ContractId}; indicator state remains retryable.",
                    nameof(ApiApplicationStartupActivities), nameof(StartRealtimeAnalyticsAsync), es.ContractId);
            }
        }
        if ((storedIndicatorWarmup is not null || liveSeedReplay is not null) && liveSeedBars.Length != 48)
            throw new InvalidOperationException("ATR.FIVE_MINUTE.SEED_INCOMPLETE: 48 qualified completed overnight bars are required before attaching session analytics; initialization will retry.");
        await Task.WhenAll(activations.Select(InitializeActivationAsync)).WaitAsync(options.ParticipantTimeout, cancellationToken).ConfigureAwait(false);

        async Task InitializeActivationAsync(FuturesIntradaySignalActivation activation)
        {
            // The historical Start commands also attach the live processors.
            if (storedIndicatorWarmup is not null
                && activation.TimeFrame is TimeFrameType.FifteenSeconds or TimeFrameType.OneMinute
                && await storedIndicatorWarmup.WarmShortFrameAsync(es.ContractId, valueDate, activation.TimeFrame, cancellationToken).ConfigureAwait(false))
                return;

            await Task.WhenAll(new[]
            {
                RequireAcceptedAsync(
                    activation.TimeFrame == TimeFrameType.FiveMinutes && liveSeedBars.Length == 48
                        ? StartSeededFiveMinuteRsiAsync(activation.Rsi, liveSeedBars, cancellationToken)
                        : analyticsCommandApi.StartFuturesRsiSignalAsync(activation.Rsi),
                    $"RSI {activation.TimeFrame}"),
                // RSI13 serves TDI. Regime Discovery explicitly requires RSI14;
                // running the first does not satisfy the second's identity.
                RequireAcceptedAsync(
                    activation.TimeFrame == TimeFrameType.FiveMinutes && liveSeedBars.Length == 48
                        ? StartSeededFiveMinuteRsiAsync(activation.Rsi with { PeriodLength = 14 }, liveSeedBars, cancellationToken)
                        : analyticsCommandApi.StartFuturesRsiSignalAsync(activation.Rsi with { PeriodLength = 14 }),
                    $"RSI14 {activation.TimeFrame}"),
                RequireAcceptedAsync(
                    activation.TimeFrame == TimeFrameType.FiveMinutes && liveSeedBars.Length == 48
                        ? StartSeededFiveMinuteAtrAsync(activation.Atr, liveSeedBars, cancellationToken)
                        : analyticsCommandApi.StartFuturesAtrSignalAsync(activation.Atr),
                    $"ATR {activation.TimeFrame}"),
                RequireAcceptedAsync(
                    activation.TimeFrame == TimeFrameType.FiveMinutes && liveSeedBars.Length == 48
                        ? StartSeededFiveMinuteAdxAsync(activation.Adx, liveSeedBars, cancellationToken)
                        : analyticsCommandApi.StartFuturesAdxSignalAsync(activation.Adx),
                    $"ADX {activation.TimeFrame}"),
                RequireAcceptedAsync(
                    activation.TimeFrame == TimeFrameType.FiveMinutes && liveSeedBars.Length == 48
                        ? StartSeededFiveMinuteMacdAsync(activation.Macd, liveSeedBars, cancellationToken)
                        : analyticsCommandApi.StartFuturesMacdSignalAsync(activation.Macd),
                    $"MACD {activation.TimeFrame}")
            }).ConfigureAwait(false);
        }

        await WaitForRealtimeAnalyticsAttachmentsAsync(activations, cancellationToken)
            .ConfigureAwait(false);
        if (liveSeedBars.Length != 48)
            await SeedMarketOutlookIndicatorsAsync(
                    es.ContractId,
                    valueDate,
                    liveSeedBars,
                    cancellationToken)
                .ConfigureAwait(false);
        else
            logger.LogInformation(
                "{Component}.{Method} "+"Submitted five-minute RSI and TDI window plus ADX, ATR, and MACD initialization from {BarCount} Databento Historical/Live bars for {ContractId}.",nameof(ApiApplicationStartupActivities),nameof(StartRealtimeAnalyticsAsync),                liveSeedBars.Length,es.ContractId);
    }

    async Task<ServiceResult<Guid>> StartSeededFiveMinuteAdxAsync(
        FuturesAdxSignalEntityId entityId, FuturesTradeSessionBarReadModel[] bars,
        CancellationToken cancellationToken)
    {
        var command = new StartFuturesAdxSignalCommand(entityId)
        {
            CommandId = Guid.CreateVersion7(), PostEvents = true,
            Subject = new ActorSubject(ActorType.Command,
                StartFuturesAdxSignalCommand.Actor, StartFuturesAdxSignalCommand.Verb, entityId.Format()),
            HistoricalSeed = bars
        };
        return await actorService!.RequestAsync<StartFuturesAdxSignalCommand,
            FuturesAdxSignalEntityId>(command, cancellationToken).ConfigureAwait(false);
    }

    async Task<ServiceResult<Guid>> StartSeededFiveMinuteAtrAsync(
        FuturesAtrSignalEntityId entityId, FuturesTradeSessionBarReadModel[] bars,
        CancellationToken cancellationToken)
    {
        var command = new StartFuturesAtrSignalCommand(entityId)
        {
            CommandId = Guid.CreateVersion7(), PostEvents = true,
            Subject = new ActorSubject(ActorType.Command,
                StartFuturesAtrSignalCommand.Actor, StartFuturesAtrSignalCommand.Verb, entityId.Format()),
            HistoricalSeed = bars
        };
        return await actorService!.RequestAsync<StartFuturesAtrSignalCommand,
            FuturesAtrSignalEntityId>(command, cancellationToken).ConfigureAwait(false);
    }

    async Task<ServiceResult<Guid>> StartSeededFiveMinuteMacdAsync(
        FuturesMacdSignalEntityId entityId, FuturesTradeSessionBarReadModel[] bars,
        CancellationToken cancellationToken)
    {
        var command = new StartFuturesMacdSignalCommand(entityId)
        {
            CommandId = Guid.CreateVersion7(), PostEvents = true,
            Subject = new ActorSubject(ActorType.Command,
                StartFuturesMacdSignalCommand.Actor, StartFuturesMacdSignalCommand.Verb, entityId.Format()),
            HistoricalSeed = bars
        };
        return await actorService!.RequestAsync<StartFuturesMacdSignalCommand,
            FuturesMacdSignalEntityId>(command, cancellationToken).ConfigureAwait(false);
    }

    async Task SeedMarketOutlookIndicatorsAsync(
        string contractId,
        DateOnly valueDate,
        FuturesTradeSessionBarReadModel[] liveSeedBars,
        CancellationToken cancellationToken)
    {
        if (marketSessionCalendar is null || actorService is null)
        {
            logger.LogWarning(
                "{Component}.{Method} "+"Market Outlook five-minute historical seed is unavailable because its startup dependencies are not registered.",nameof(ApiApplicationStartupActivities),nameof(SeedMarketOutlookIndicatorsAsync));
            return;
        }

        const int requestedBars = FuturesMacdConfiguration.ConventionalSlowEmaPeriod
            + FuturesMacdConfiguration.ConventionalSignalEmaPeriod;
        var cutoff = timeProvider.GetUtcNow();
        FuturesTradeSessionBarReadModel[] bars = liveSeedBars.Length == 48
            ? liveSeedBars.TakeLast(requestedBars).ToArray() : [];
        try
        {
            if (bars.Length == 0)
                bars = await ReadFiveMinuteSeedBarsAsync(
                    contractId,
                    requestedBars,
                    cutoff,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,                "{Component}.{Method} "+"Market Outlook five-minute historical seed failed for {ContractId}; live signals will warm from empty state.",nameof(ApiApplicationStartupActivities),nameof(SeedMarketOutlookIndicatorsAsync),                contractId);
            return;
        }

        if (bars.Length != requestedBars)
        {
            logger.LogInformation(
                "{Component}.{Method} "+"Market Outlook five-minute historical seed is incomplete for {ContractId}; ADX, ATR, and MACD will warm from live bars.",nameof(ApiApplicationStartupActivities),nameof(SeedMarketOutlookIndicatorsAsync),                contractId);
            return;
        }

        foreach (var bar in bars)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var timestamp = TimeOnly.FromDateTime(bar.LastMarketEventUtc.UtcDateTime);
            var adxId = new FuturesAdxSignalId(
                contractId,
                valueDate,
                TimeFrameType.FiveMinutes,
                FuturesIntradaySignalActivationProfile.AdxPeriodLength,
                timestamp);
            var atrId = new FuturesAtrSignalId(
                contractId,
                valueDate,
                TimeFrameType.FiveMinutes,
                FuturesIntradaySignalActivationProfile.AtrPeriodLength,
                timestamp);
            var macdId = new FuturesMacdSignalId(
                contractId,
                valueDate,
                TimeFrameType.FiveMinutes,
                FuturesMacdConfiguration.ConventionalSignalEmaPeriod,
                FuturesMacdConfiguration.ConventionalFastEmaPeriod,
                FuturesMacdConfiguration.ConventionalSlowEmaPeriod,
                timestamp);

            var adxAccepted = await SubmitHistoricalSeedAsync(
                    new GenerateFuturesAdxSignalCommand(adxId, bar.Close, bar, true),
                    adxId.ToEntityId(),
                    cancellationToken).ConfigureAwait(false);
            var atrAccepted = await SubmitHistoricalSeedAsync(
                    new GenerateFuturesAtrSignalCommand(atrId, bar.Close, bar, true),
                    atrId.ToEntityId(),
                    cancellationToken).ConfigureAwait(false);
            var macdAccepted = await SubmitHistoricalSeedAsync(
                    new GenerateFuturesMacdSignalCommand(macdId, bar.Close, bar, true),
                    macdId.ToEntityId(),
                    cancellationToken).ConfigureAwait(false);
            if (!adxAccepted || !atrAccepted || !macdAccepted)
            {
                logger.LogWarning(
                    "{Component}.{Method} "+"Market Outlook five-minute historical seed was rejected for {ContractId}; live bars will continue warming the indicators.",nameof(ApiApplicationStartupActivities),nameof(SeedMarketOutlookIndicatorsAsync),                    contractId);
                return;
            }
        }

        logger.LogInformation(
            "{Component}.{Method} "+"Market Outlook five-minute seed submitted {BarCount} bars for ADX, ATR, and MACD on {ContractId}; liveReplay={LiveReplay}.",nameof(ApiApplicationStartupActivities),nameof(SeedMarketOutlookIndicatorsAsync),            bars.Length,            contractId,            liveSeedBars.Length == 48);
    }

    async Task<TomasAI.IFM.Shared.EventSourcing.ServiceResult<Guid>> StartSeededFiveMinuteRsiAsync(
        FuturesRsiSignalEntityId entityId,
        FuturesTradeSessionBarReadModel[] bars,
        CancellationToken cancellationToken)
    {
        var command = CreateSeededFiveMinuteRsiCommand(entityId,bars);
        return await actorService!.RequestAsync<StartFuturesRsiSignalCommand,
            FuturesRsiSignalEntityId>(command, cancellationToken).ConfigureAwait(false);
    }

    internal static StartFuturesRsiSignalCommand CreateSeededFiveMinuteRsiCommand(
        FuturesRsiSignalEntityId entityId, FuturesTradeSessionBarReadModel[] bars) => new(entityId)
        {
            CommandId = Guid.CreateVersion7(),
            PostEvents = true,
            Subject = new ActorSubject(ActorType.Command,
                StartFuturesRsiSignalCommand.Actor,
                StartFuturesRsiSignalCommand.Verb, entityId.Format()),
            // Calculation time may precede or follow the completed interval.
            // Seed windows must be anchored to the actual final interval boundary.
            HistoricalSeed = new FuturesRsiHistoricalSeed(
                bars.Length, bars[^1].IntervalEndUtc, bars, "RSI.DATABENTO_FOUR_HOUR_REPLAY"),
            ForceHistoricalInitialization = true
        };

    async Task<FuturesTradeSessionBarReadModel[]> ReadFiveMinuteSeedBarsAsync(
        string contractId,
        int count,
        DateTimeOffset cutoff,
        CancellationToken cancellationToken)
    {
        var windows = RsiHistoricalSeedWindowModel.Create(
            TimeFrameType.FiveMinutes,
            count,
            cutoff,
            marketSessionCalendar!);
        var bars = new List<FuturesTradeSessionBarReadModel>(count);
        var series = MarketSeriesIdentity.ForContract(contractId);

        foreach (var window in windows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tick = await dbContextFactory.MarketDataDb.GetFuturesTickAtOrBeforeAsync(
                    contractId,
                    window.ValueDate,
                    TimeOnly.FromDateTime(window.EndUtc.AddTicks(-1).UtcDateTime),
                    cancellationToken)
                .ConfigureAwait(false);
            if (tick is null || tick.Price <= 0)
                return [];

            var session = marketSessionCalendar!.GetSession(window.ValueDate);
            var observed = new DateTimeOffset(
                DateOnly.FromDateTime(session.StartUtc.UtcDateTime)
                    .ToDateTime(tick.TickTime, DateTimeKind.Utc));
            if (observed < session.StartUtc)
                observed = observed.AddDays(1);
            if (observed < window.StartUtc || observed >= window.EndUtc)
                return [];

            bars.Add(new FuturesTradeSessionBarReadModel
            {
                MarketSeriesIdentity = series,
                ObservationId = FuturesTradeSessionBarId.Create(
                    series,
                    TimeFrameType.FiveMinutes,
                    window.EndUtc,
                    0),
                ContractId = contractId,
                ValueDate = window.ValueDate,
                TimeFrame = TimeFrameType.FiveMinutes,
                IntervalStartUtc = window.StartUtc,
                IntervalEndUtc = window.EndUtc,
                Open = tick.Price,
                High = tick.Price,
                Low = tick.Price,
                Close = tick.Price,
                FirstMarketEventUtc = observed,
                LastMarketEventUtc = observed,
                CalculatedAtUtc = cutoff,
                IsComplete = true,
                IsValid = true,
                CalculationVersion = "market-outlook-five-minute-seed-v1",
                CalculationMethod = MarketSignalCalculationMethod.NormalizedHistoricalAggregate
            });
        }

        return bars.Count == count ? bars.ToArray() : [];
    }

    async Task<bool> SubmitHistoricalSeedAsync<TCommand, TEntityId>(
        TCommand command,
        TEntityId entityId,
        CancellationToken cancellationToken)
        where TCommand : class, ICommand<TEntityId>
        where TEntityId : IActorEntityId
    {
        var commandId = Guid.CreateVersion7();
        command = command switch
        {
            GenerateFuturesAdxSignalCommand value => (TCommand)(object)(value with
            {
                CommandId = commandId,
                Subject = new ActorSubject(
                    ActorType.Command,
                    GenerateFuturesAdxSignalCommand.Actor,
                    GenerateFuturesAdxSignalCommand.Verb,
                    entityId.Format())
            }),
            GenerateFuturesAtrSignalCommand value => (TCommand)(object)(value with
            {
                CommandId = commandId,
                Subject = new ActorSubject(
                    ActorType.Command,
                    GenerateFuturesAtrSignalCommand.Actor,
                    GenerateFuturesAtrSignalCommand.Verb,
                    entityId.Format())
            }),
            GenerateFuturesMacdSignalCommand value => (TCommand)(object)(value with
            {
                CommandId = commandId,
                Subject = new ActorSubject(
                    ActorType.Command,
                    GenerateFuturesMacdSignalCommand.Actor,
                    GenerateFuturesMacdSignalCommand.Verb,
                    entityId.Format())
            }),
            _ => throw new ArgumentOutOfRangeException(nameof(command))
        };
        const int maximumAttempts = 3;
        for (var attempt = 1; attempt <= maximumAttempts; attempt++)
        {
            try
            {
                var result = await actorService!.RequestAsync<TCommand, TEntityId>(
                        command,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (result.Success)
                    return true;
                if (attempt == maximumAttempts)
                {
                    logger.LogWarning(
                        "{Component}.{Method} "+"Historical accumulator replay rejected {CommandType} after {AttemptCount} attempts. ErrorCode={ErrorCode}; Error={ErrorMessage}",nameof(ApiApplicationStartupActivities),nameof(SubmitHistoricalSeedAsync),                        typeof(TCommand).Name,                        maximumAttempts,                        result.ErrorCode,                        result.ErrorMessage);
                    return false;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (attempt < maximumAttempts)
            {
                logger.LogWarning(
                    exception,                    "{Component}.{Method} "+"Historical accumulator replay transport failed for {CommandType}; retrying attempt {NextAttempt} of {AttemptCount}.",nameof(ApiApplicationStartupActivities),nameof(SubmitHistoricalSeedAsync),                    typeof(TCommand).Name,                    attempt + 1,                    maximumAttempts);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100 * attempt), physicalClock, cancellationToken)
                .ConfigureAwait(false);
        }
        return false;
    }

    public async ValueTask<ApplicationStartupActivityOutcome> QualifyOperationalStateAsync(
        ApplicationStartupContext context,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!marketOutlookOperations.GetMetrics().IsProcessorReady)
            throw new InvalidOperationException("The local Market Outlook processor is not ready.");
        // Historical warmup runs concurrently with the feed branch. It validates its own
        // drained Market Outlook snapshot before completing, and its result participates
        // in the final startup aggregate. A snapshot absent here can still be in flight.
        if (marketSessionAuthority.Current.ActiveValueDate is not null
            && !marketDataApi.IsDatabentoFeedUp())
            throw new InvalidOperationException("Databento did not satisfy the bounded up/down qualification probe.");
        if (businessServices is not null) await businessServices.StartAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation(
            "{Component}.{Method} "+"Application operational qualification passed for value date {ValueDate}.",nameof(ApiApplicationStartupActivities),nameof(QualifyOperationalStateAsync),            context.ValueDate);
        return ApplicationStartupActivityOutcome.AlreadySatisfied;
    }

    bool HistoricalWarmupRequired() => historicalWarmupOptions.Enabled;

    async Task RequireWarmDailyMarketOutlookAsync(
        string contractId,
        DateOnly valueDate,
        CancellationToken cancellationToken)
    {
        var drained = await marketOutlookOperations.WaitForIdleAsync(
            options.ParticipantTimeout, cancellationToken).ConfigureAwait(false);
        if (!drained)
            throw new TimeoutException(
                $"Market Outlook did not apply the historical warm-up within {options.ParticipantTimeout}.");
        RequireWarmDailyMarketOutlook(contractId, valueDate);
    }

    void RequireWarmDailyMarketOutlook(string contractId, DateOnly valueDate)
    {
        if (!HasWarmDailyMarketOutlook(contractId, valueDate, out var detail))
            throw new InvalidOperationException(detail);
    }

    bool HasWarmDailyMarketOutlook(string contractId, DateOnly valueDate, out string detail)
    {
        var entityId = new MarketOutlookEntityId(contractId, valueDate);
        if (!marketOutlookCache.TryGetCurrent(entityId, out var snapshot))
        {
            detail = $"Market Outlook has no snapshot after historical warm-up for {entityId.Format()}.";
            return false;
        }
        if (!snapshot.HasWarmDailyAnalytics
            || snapshot.FuturesEmaSignal is not { IsWarm: true }
            || snapshot.FuturesBbSignal is not { IsWarm: true })
        {
            detail = $"Market Outlook historical warm-up is incomplete for {entityId.Format()}: {snapshot.MissingInputs}";
            return false;
        }
        detail = string.Empty;
        return true;
    }

    FuturesContractV3ReadModel RequiredEsContract(DateOnly valueDate)
    {
        if (contractsByValueDate.TryGetValue(valueDate, out var contracts))
        {
            var es = contracts.FirstOrDefault(contract =>
                StringComparer.OrdinalIgnoreCase.Equals(contract.Symbol, "ES"));
            if (es is not null)
                return es;
        }
        throw new InvalidOperationException("The qualified current ES contract is unavailable.");
    }

    async Task WaitForMarketDataStateAsync(
        bool expectedRunning,
        DateOnly? expectedValueDate,
        string operation,
        CancellationToken cancellationToken)
    {
        var startedAt = physicalClock.GetTimestamp();
        while (physicalClock.GetElapsedTime(startedAt) < options.ParticipantTimeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var status = await marketDataFeedQueryApi.GetRuntimeStatusAsync().ConfigureAwait(false);
            if (status.Success
                && status.Value is { IsValid: true } current
                && current.IsRunning == expectedRunning
                && current.ActiveValueDate == expectedValueDate
                && marketDataApi.IsDatabentoFeedUp() == expectedRunning)
                return;
            await Task.Delay(TimeSpan.FromMilliseconds(250), physicalClock, cancellationToken)
                .ConfigureAwait(false);
        }
        throw new TimeoutException(
            $"Market Data did not reach the qualified {operation} state within {options.ParticipantTimeout}.");
    }

    async Task WaitForHistoricalAnalyticsWarmupAsync(
        Guid attemptId,
        CancellationToken cancellationToken)
    {
        var startedAt = physicalClock.GetTimestamp();
        while (physicalClock.GetElapsedTime(startedAt) < options.ParticipantTimeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var state = await historicalDataLoaderStore.GetAsync(attemptId, cancellationToken)
                .ConfigureAwait(false);
            if (state?.Status == HistoricalDataLoaderStatus.Completed)
                return;
            if (state?.Status == HistoricalDataLoaderStatus.Failed)
                throw new InvalidOperationException(
                    $"Historical Analytics warm-up {attemptId} failed: {state.ErrorMessage}");
            await Task.Delay(TimeSpan.FromMilliseconds(250), physicalClock, cancellationToken)
                .ConfigureAwait(false);
        }
        throw new TimeoutException(
            $"Historical Analytics warm-up {attemptId} did not complete within {options.ParticipantTimeout}.");
    }

    async Task WaitForInitializedIndicatorsAsync(string contractId, DateOnly valueDate, CancellationToken cancellationToken)
    {
        var entityId = new MarketOutlookEntityId(contractId, valueDate);
        var startedAt = physicalClock.GetTimestamp();
        while (physicalClock.GetElapsedTime(startedAt) < options.ParticipantTimeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (marketOutlookCache.TryGetInputs(entityId, out var inputs)
                && SessionIndicatorReadiness.IsReady(inputs, contractId, valueDate)) return;
            await Task.Delay(TimeSpan.FromMilliseconds(250), physicalClock, cancellationToken).ConfigureAwait(false);
        }
        throw new TimeoutException($"ADX, ATR, MACD, RSI and TDI initialization did not produce current-session five-minute values for {contractId} on {valueDate:yyyy-MM-dd}.");
    }

    async Task WaitForRealtimeAnalyticsAttachmentsAsync(
        IReadOnlyCollection<FuturesIntradaySignalActivation> activations,
        CancellationToken cancellationToken)
    {
        var expectedRsi = activations.SelectMany(value => new[] { value.Rsi, value.Rsi with { PeriodLength = 14 } }).ToHashSet();
        var expectedAtr = activations.Select(value => value.Atr).ToHashSet();
        var expectedAdx = activations.Select(value => value.Adx).ToHashSet();
        var expectedMacd = activations.Select(value => value.Macd).ToHashSet();
        var startedAt = physicalClock.GetTimestamp();

        while (physicalClock.GetElapsedTime(startedAt) < options.ParticipantTimeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (expectedRsi.IsSubsetOf(
                    FuturesTradeSessionBarAttachmentRegistry<FuturesRsiSignalEntityId>.Snapshot())
                && expectedAtr.IsSubsetOf(
                    FuturesTradeSessionBarAttachmentRegistry<FuturesAtrSignalEntityId>.Snapshot())
                && expectedAdx.IsSubsetOf(
                    FuturesTradeSessionBarAttachmentRegistry<FuturesAdxSignalEntityId>.Snapshot())
                && expectedMacd.IsSubsetOf(
                    FuturesTradeSessionBarAttachmentRegistry<FuturesMacdSignalEntityId>.Snapshot()))
                return;
            await Task.Delay(TimeSpan.FromMilliseconds(250), physicalClock, cancellationToken)
                .ConfigureAwait(false);
        }
        throw new TimeoutException(
            $"Realtime Analytics consumers did not attach within {options.ParticipantTimeout}.");
    }

    static async Task RequireAcceptedAsync(
        Task<TomasAI.IFM.Shared.EventSourcing.ServiceResult<Guid>> operation,
        string activity)
    {
        var result = await operation.ConfigureAwait(false);
        if (!result.Success)
            throw new InvalidOperationException(
                $"{activity} start command was rejected ({result.ErrorCode}): {result.ErrorMessage}");
    }
}
