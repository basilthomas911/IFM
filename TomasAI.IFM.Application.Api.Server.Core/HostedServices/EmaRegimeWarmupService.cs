using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Actors;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Analytics.RegimeDiscovery;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RegimeDiscovery.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Options;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Api.Server.Core.HostedServices;

/// <summary>Independent, retryable background EMA initialization; no workflow waits on another horizon's history.</summary>
public sealed class EmaRegimeWarmupService(IDbContextFactory databases, IMarketDataApi market, IActorService actors,
    IMarketSessionCalendar calendar, TimeProvider clock, RegimeDiscoveryExecutionOptions options,
    ILogger<EmaRegimeWarmupService> logger, IActorRuntimeStartupSignal actorRuntimeStartup,
    ApplicationAnalyticsScope? scope = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.CalculationPolicy != EmaStackRegimePolicy.Version) return;
        scope?.RequireClock(clock);
        // Hosted services start concurrently. SeedBatch needs the command consumers,
        // not just an available market-data Host or database checkpoint.
        await actorRuntimeStartup.WaitAsync(stoppingToken).ConfigureAwait(false);
        await Task.WhenAll((scope?.Horizons ?? new[] { TimeFrameType.Daily, TimeFrameType.Weekly, TimeFrameType.Monthly })
            .Select(horizon => RunHorizonAsync(horizon, stoppingToken))).ConfigureAwait(false);
    }

    async Task RunHorizonAsync(TimeFrameType horizon, CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        try
        {
            do
            {
                // Each horizon owns its retry loop as well as its acquisition budget.
                // A long Weekly download cannot hold Daily or Monthly refreshes.
                await WarmHorizonAsync(horizon, stoppingToken).ConfigureAwait(false);
            } while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    internal async Task<bool> WarmHorizonAsync(TimeFrameType horizon, CancellationToken token)
    {
        try
        {
            if (!market.TryGetOnTheRunFuturesContract("ES", out var contract))
            {
                var date = calendar.GetValueDate(clock.GetUtcNow());
                var contracts = await market.PrepareSessionAsync(date, token).ConfigureAwait(false);
                contract = contracts.Where(item => item.Symbol == "ES" && item.IsValid && item.LastTradeDate >= date
                        && item.LastTradeDate.Month is 3 or 6 or 9 or 12)
                    .OrderBy(item => item.LastTradeDate).ThenBy(item => item.ContractId, StringComparer.Ordinal).FirstOrDefault();
                if (contract is null) return false;
            }
            return await RestoreOrSeedAsync(contract.ContractId, horizon, token).ConfigureAwait(false);
        }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            logger.LogWarning(error, "EMA contract preparation remains pending for {Horizon}; retrying.", horizon);
            return false;
        }
    }

    /// <summary>In replay cold initialization, commits an overlapping BB checkpoint before EMA continuations can race the later paired warmup.</summary>
    internal static async Task SeedEmaStateAsync(IActorService actors, FuturesTradeSessionBarEntityId entity,
        FuturesTradeSessionBarReadModel[] bars, bool resume, ApplicationAnalyticsScope? scope, CancellationToken token)
    {
        if (!resume && scope?.StoredFrames.Contains(entity.TimeFrame) == true)
        {
            // Match the existing paired indicator owner's window exactly. A longer
            // EMA200 calibration must not silently change the BB centerline seed.
            if (bars.Length < StoredSessionIndicatorWarmup.BandSeedCount)
                throw new InvalidOperationException("Replay BB initialization requires its complete stored indicator window.");
            await StoredSessionIndicatorWarmup.SeedBandCheckpointAsync(actors, entity,
                bars[^StoredSessionIndicatorWarmup.BandSeedCount..], token).ConfigureAwait(false);
        }
        var result = await actors.RequestAsync<SeedFuturesEmaSignalsCommand, FuturesTradeSessionBarEntityId>(new()
        {
            EntityId = entity, CommandId = Guid.CreateVersion7(), PostEvents = true, Observations = bars, InitializeEma200 = !resume,
            Subject = new(ActorType.Command, SeedFuturesEmaSignalsCommand.Actor, SeedFuturesEmaSignalsCommand.Verb, entity.Format())
        }, token).ConfigureAwait(false);
        if (!result.Success) throw new InvalidOperationException(result.ErrorMessage);
    }

    public async Task<bool> RestoreOrSeedAsync(string contract, TimeFrameType horizon, CancellationToken token)
    {
        scope?.RequireClock(clock);
        var frame = EmaStackRegimePolicy.Frame(horizon);
        try
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
            budget.CancelAfter(TimeSpan.FromMinutes(4));
            var ct = budget.Token;
            var date = calendar.GetValueDate(clock.GetUtcNow());
            var series = StoredSessionIndicatorWarmup.LiveIndicatorSeries(contract);
            var signal = await databases.MarketDataDb.GetLatestFuturesEmaSignalForTimeFrameAsync(series, date, frame, ct).ConfigureAwait(false);
            if (signal is { IsWarm: true, Ema20: > 0, Ema50: > 0, Ema200: > 0, Metadata.IsValid: true })
            {
                RegimeDiscoverySignalCacheAdapter.Publish(signal);
                var minimum = RsiHistoricalSeedWindowModel.Create(frame, 1, clock.GetUtcNow().AddSeconds(-30), calendar)[0].StartUtc;
                if (signal.Metadata.MarketDataAsOfUtc >= minimum) return true;
            }
            var resume = signal is { IsWarm: true, Ema20: > 0, Ema50: > 0, Ema200: > 0, Metadata.IsValid: true };
            // A durable warm checkpoint needs only its missing suffix, not another
            // contract-lifetime download of 300 sessions on every stale observation.
            var original = resume
                ? await market.ReadIndicatorSeedBarsAsync(contract, frame, ct).ConfigureAwait(false)
                : await market.ReadEmaSeedBarsAsync(contract, frame, 300, ct).ConfigureAwait(false);
            // A warm checkpoint can outlive a qualified retained suffix at rollover.
            // Bootstrap independently when recovery cannot supply that suffix; retain the
            // original checkpoint until qualified replacement state is actually committed.
            if (resume && (original.Length == 0
                || original.Any(b => !b.IsComplete || !b.IsValid || b.ContractId != contract || b.TimeFrame != frame)
                || signal!.Metadata.MarketDataAsOfUtc <
                    RsiHistoricalSeedWindowModel.Create(frame, 1, original[0].IntervalStartUtc, calendar)[0].StartUtc))
            {
                logger.LogInformation("EMA {Horizon} resume is not qualified for {Contract}: {Count} {Frame} bars; requesting 300-bar bootstrap. Durable checkpoint retained.",
                    horizon, contract, original.Length, frame);
                resume = false;
                original = await market.ReadEmaSeedBarsAsync(contract, frame, 300, ct).ConfigureAwait(false);
            }
            if (original.Length < (resume ? 1 : 200) || original.Any(b => !b.IsComplete || !b.IsValid || b.ContractId != contract || b.TimeFrame != frame)) return false;
            var bars = original.Select(bar => bar with { MarketSeriesIdentity = series,
                ObservationId = FuturesTradeSessionBarId.Create(series, frame, bar.IntervalEndUtc, bar.LastSourceSequence) }).ToArray();
            // Preserve source bars durably as well as the actor's full EMA checkpoint.
            foreach (var bar in bars)
                _ = await ((IHistoricalObservationStore)databases.MarketDataDb).TryWriteObservationAsync(bar, ct).ConfigureAwait(false);
            var entity = new FuturesTradeSessionBarEntityId(series, frame);
            await SeedEmaStateAsync(actors, entity, bars, resume, scope, ct).ConfigureAwait(false);
            signal = await databases.MarketDataDb.GetLatestFuturesEmaSignalForTimeFrameAsync(series, date, frame, ct).ConfigureAwait(false);
            if (signal is not { IsWarm: true, Ema20: > 0, Ema50: > 0, Ema200: > 0, Metadata.IsValid: true }) return false;
            RegimeDiscoverySignalCacheAdapter.Publish(signal);
            logger.LogInformation("EMA-only Regime Discovery restored {Contract} {Horizon} from {Count} completed {Frame} bars through {AsOf}.", contract, horizon, bars.Length, frame, signal.Metadata.MarketDataAsOfUtc);
            return signal.Metadata.MarketDataAsOfUtc >= RsiHistoricalSeedWindowModel.Create(frame, 1, clock.GetUtcNow().AddSeconds(-30), calendar)[0].StartUtc;
        }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            logger.LogWarning(error, "EMA-only {Horizon} history remains unavailable for {Contract}; other horizons continue independently.", horizon, contract);
            return false;
        }
    }
}
