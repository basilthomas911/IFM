using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

/// <summary>File-backed seeds and typed access to bound normal preparation/reference owners.
/// Missing owners remain explicit NoCoverage. API results do not certify indicator actor readiness.</summary>
public sealed partial class ReplaySeedHostServices : ReplayHostServicesBase, TomasAI.IFM.Shared.EventModelActor.Contracts.IReplayClockBinding
{
    IReadOnlyDictionary<string, ReplayWarmupBarArchive> sources;
    readonly IMarketSessionCalendar calendar;
    readonly ReplayTimeProvider clock;
    readonly SemaphoreSlim recoveryClose = new(1, 1);
    Func<DateTimeOffset?>? seedCutoff;
    IReplaySessionPreparation? sessionPreparation;
    readonly Func<string, DateTimeOffset?>? contractSeedCutoff;
    readonly Func<IMarketDataHistoricalApi>? historical;
    readonly Func<TomasAI.IFM.Application.MarketData.Historical.HistoricalDataLoader>? historyLoader;
    readonly Func<TomasAI.IFM.Application.MarketData.TradeStrategySymbols.InstrumentDefinitionRefresh>? referenceRefresh;
    readonly ReplayReferenceServiceBinding? referenceData;
    ReplayEsCommittedSubscriptions? subscriptions;
    readonly ReplayFuturesApplicationServices? market;
    ReplayEsCompositionPreparation? composition;
    readonly TomasAI.IFM.Domain.Trade.Shared.Recovery.ITradeFeedRecoveryStore? tradeRecovery;
    TimeProvider TomasAI.IFM.Shared.EventModelActor.Contracts.IReplayClockBinding.BusinessClock => clock;
    public ReplaySeedHostServices(ReplayTimeProvider clock, IReadOnlyList<ReplayWarmupBarArchive> sources,
        IMarketSessionCalendar calendar, IReplaySessionPreparation? sessionPreparation = null,
        ReplayEsCommittedSubscriptions? subscriptions = null,
        ReplayFuturesApplicationServices? market = null, ReplayEsCompositionPreparation? composition = null,
        TomasAI.IFM.Domain.Trade.Shared.Recovery.ITradeFeedRecoveryStore? tradeRecovery = null,
        Func<DateTimeOffset?>? seedCutoff = null, Func<string, DateTimeOffset?>? contractSeedCutoff = null,
        Func<IMarketDataHistoricalApi>? historical = null, Func<TomasAI.IFM.Application.MarketData.Historical.HistoricalDataLoader>? historyLoader = null,
        Func<TomasAI.IFM.Application.MarketData.TradeStrategySymbols.InstrumentDefinitionRefresh>? referenceRefresh = null,
        ReplayReferenceServiceBinding? referenceData = null)
    {
        ArgumentNullException.ThrowIfNull(clock); ArgumentNullException.ThrowIfNull(sources);
        this.clock = clock;
        this.seedCutoff = seedCutoff;
        this.contractSeedCutoff = contractSeedCutoff;
        this.historical = historical; this.historyLoader = historyLoader;
        this.referenceRefresh = referenceRefresh;
        if(referenceData is not null&&!ReferenceEquals(referenceData.Source.BusinessClock,clock))
            throw new InvalidDataException("REPLAY.REFERENCE.CLOCK_BINDING");
        this.referenceData=referenceData;
        if (sessionPreparation is not null && !ReferenceEquals(sessionPreparation.BusinessClock, clock))
            throw new ArgumentException("Session preparation must share the exact run clock.", nameof(sessionPreparation));
        this.sessionPreparation = sessionPreparation;
        if (subscriptions is not null && !ReferenceEquals(subscriptions.BusinessClock, clock))
            throw new ArgumentException("Subscription realization must share the exact run clock.", nameof(subscriptions));
        this.subscriptions = subscriptions;
        if (market is not null && !ReferenceEquals(((TomasAI.IFM.Shared.EventModelActor.Contracts.IReplayClockBinding)market).BusinessClock, clock))
            throw new ArgumentException("Backend status must observe the exact replay market owner.", nameof(market));
        this.market = market;
        if (composition is not null && !ReferenceEquals(composition.BusinessClock, clock))
            throw new ArgumentException("Composition preparation must share the exact run clock.", nameof(composition));
        this.composition = composition;
        this.tradeRecovery = tradeRecovery;
        this.calendar = calendar ?? throw new ArgumentNullException(nameof(calendar));
        if (sources.Count is < 1 or > 16 || sources.Any(s => s is null)) throw new ArgumentException("Bounded prepared sources are required.", nameof(sources));
        foreach (var source in sources) source.RequireClock(clock);
        this.sources = sources.ToDictionary(s => s.Source.Contract, StringComparer.Ordinal);
    }
    internal void ReplaceSession(IReadOnlyList<ReplayWarmupBarArchive> nextSources,ReplayEsSessionPreparation? nextPreparation,
        ReplayEsCommittedSubscriptions? nextSubscriptions,ReplayEsCompositionPreparation? nextComposition,
        Func<DateTimeOffset?> nextSeedCutoff,ReplayCausalBarrier barrier,ReplayCausalBarrier.Work frame)
    {
        frame.RequireOwner(barrier);barrier.RequireFrame(clock.Identity,frame.FrameId);
        if(clock.ReplayFrameId!=frame.FrameId)throw new InvalidOperationException("REPLAY.SESSION.SEED_FRAME_FENCED");
        var validated=new ReplaySeedHostServices(clock,nextSources,calendar,nextPreparation,nextSubscriptions,market,nextComposition,tradeRecovery,nextSeedCutoff,
            historical:historical,historyLoader:historyLoader,referenceRefresh:referenceRefresh,referenceData:referenceData);
        sources=validated.sources;sessionPreparation=validated.sessionPreparation;subscriptions=validated.subscriptions;
        composition=validated.composition;seedCutoff=validated.seedCutoff;
    }

    public override IOptionChainCache OptionChainCache => EsOnlyOptionCache.Instance;
    public override Task<TomasAI.IFM.Domain.Trade.Shared.Recovery.TradeFeedRecoveryRegistration[]> ReadTradeFeedRecoveryAsync(
        DateOnly date, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tradeRecovery is null) throw new ReplayNoCoverageException("RunTradeFeedRecoveryStore");
        if (calendar.GetValueDate(clock.GetUtcNow()) != date)
            throw new ReplayNoCoverageException("RunTradeFeedRecoveryValueDate");
        // Observe the normal run-owned persistence. A fresh run may be empty;
        // retained intent must remain visible and unsupported restoration fails closed.
        return tradeRecovery.ReadAsync(date, cancellationToken);
    }
    public override async Task<bool> CloseTradeFeedRecoveryAsync(DateOnly date, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tradeRecovery is null || market is null) throw new ReplayNoCoverageException("RunTradeFeedRecoveryCloseOwner");
        if (clock.ReplayFrameId is null) throw new InvalidOperationException("REPLAY.RECOVERY_CLOSE.FRAME_REQUIRED");
        var bounds = calendar.GetSession(date); var now = clock.GetUtcNow();
        if (now < bounds.StartUtc || now > bounds.EndUtc
            || market.GetRuntimeStatus().ActiveValueDate != date && !market.IsStoppedForSession(date))
            throw new ReplayNoCoverageException("RunTradeFeedRecoveryCloseValueDate");
        await recoveryClose.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // ES/Daily has no option-demand owners. Do not erase unsupported
            // registrations when their option leases cannot actually be released.
            var rows = await tradeRecovery.ReadAsync(date, cancellationToken).ConfigureAwait(false);
            if (rows.Length > 256 || rows.Any(row => row.ValueDate != date || row.UpdatedAtUtc > now))
                throw new InvalidDataException("REPLAY.RECOVERY_CLOSE.SOURCE_OR_BOUND_MISMATCH");
            if (rows.Length != 0) throw new ReplayNoCoverageException("RunOptionRecoveryLeaseRelease");
            // Use the ordinary run-owned lifecycle write even for an empty
            // futures-only scope. The owning operation is naturally idempotent.
            await tradeRecovery.CloseAsync(date, cancellationToken).ConfigureAwait(false);
            if ((await tradeRecovery.ReadAsync(date, cancellationToken).ConfigureAwait(false)).Length != 0)
                throw new InvalidOperationException("REPLAY.RECOVERY_CLOSE.INTENT_REMAINS");
            return true;
        }
        finally { recoveryClose.Release(); }
    }
    public override Task<TomasAI.IFM.Application.MarketData.Pricing.CompositionPreparationResult> PrepareCompositionAsync(
        TomasAI.IFM.Application.MarketData.Pricing.CompositionPreparationKey key,
        TomasAI.IFM.Application.MarketData.Pricing.CompositionMarketDataPlan plan, string horizon, DateTimeOffset deadline,
        CancellationToken cancellationToken = default) => composition is not null
            ? composition.PrepareAsync(key, plan, horizon, deadline, cancellationToken)
            : throw new ReplayNoCoverageException("DurableCompositionPreparation");
    public override Task<MarketDataBackendStatus> GetBackendStatusAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (market is null) throw new ReplayNoCoverageException("NativeReplayBackendStatus");
        return Task.FromResult(market.CaptureBackendStatus());
    }
    public override Task<MarketDataReadSnapshot> GetBackendReadSnapshotAsync(CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult((market??throw new ReplayNoCoverageException("NativeReplayReadSnapshotOwner")).CaptureBackendReadSnapshot());
    }
    public override Task<TomasAI.IFM.Application.MarketData.Subscriptions.DurableRealization?> ReconcileCommittedSubscriptionsAsync(
        CancellationToken cancellationToken = default) => subscriptions is not null
            ? subscriptions.ReconcileAsync(cancellationToken)
            : throw new ReplayNoCoverageException("CommittedSubscriptionRealization");
    public override Task<TomasAI.IFM.Domain.MarketData.Shared.ViewModels.FuturesContractV3ReadModel[]> PrepareSessionAsync(
        DateOnly valueDate, CancellationToken cancellationToken = default) => sessionPreparation is not null
            ? sessionPreparation.PrepareAsync(valueDate, cancellationToken)
            : throw new ReplayNoCoverageException("DurableSessionPreparation");
    public IReadOnlyList<ReplayWarmupBarSource> PreparedIndicatorSeedSources(string contractId)
        => sources.TryGetValue(contractId, out var archive) ? archive.Sources : throw new ReplayNoCoverageException("WarmupContract:" + contractId);

    /// <summary>Authenticates ordinary startup seed data at its exact requested logical cutoff.
    /// EMA preparation's earlier safety cutoff is separate from the normal indicator reader's window.</summary>
    public FuturesTradeSessionBarReadModel[] ReadPreparedIndicatorSeedsAt(string contractId, TimeFrameType frame, DateTimeOffset cutoff)
    {
        if (cutoff.Offset != TimeSpan.Zero || cutoff > clock.GetUtcNow()) throw new InvalidOperationException("REPLAY.INDICATOR_SEED.CAUSAL_UTC_CUT_REQUIRED");
        if (!sources.TryGetValue(contractId, out var source)) throw new ReplayNoCoverageException("WarmupContract:" + contractId);
        return source.ReadSeed(contractId, frame, 48, frame == TimeFrameType.Daily, calendar, cutoff);
    }

    public override Task<FuturesTradeSessionBarReadModel[]> ReadEmaSeedBarsAsync(string contractId,
        TimeFrameType timeFrame, int count, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 200); ArgumentOutOfRangeException.ThrowIfGreaterThan(count, 512);
        return Read(contractId, timeFrame, count, true, cancellationToken);
    }
    public override Task<FuturesTradeSessionBarReadModel[]> ReadIndicatorSeedBarsAsync(string contractId,
        TimeFrameType timeFrame, CancellationToken cancellationToken = default)
        => Read(contractId, timeFrame, 48, timeFrame == TimeFrameType.Daily, cancellationToken);
    public override Task<FuturesTradeSessionBarReadModel[]> ReadFiveMinuteSeedBarsAsync(string contractId,
        CancellationToken cancellationToken = default) => Read(contractId, TimeFrameType.FiveMinutes, 48, false, cancellationToken);
    Task<FuturesTradeSessionBarReadModel[]> Read(string contract, TimeFrameType frame, int count,
        bool allowQuietMinutes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!sources.TryGetValue(contract, out var source)) throw new ReplayNoCoverageException("WarmupContract:" + contract);
        return Task.FromResult(source.ReadSeed(contract, frame, count, allowQuietMinutes, calendar, contractSeedCutoff?.Invoke(contract) ?? seedCutoff?.Invoke()));
    }
    sealed class EsOnlyOptionCache : IOptionChainCache
    {
        internal static readonly EsOnlyOptionCache Instance = new();
        public OptionChainCacheStatus GetStatus(OptionChainCacheScope scope)
            => new(false, 0, null, null, 0, "REPLAY.NO_COVERAGE: ES/Daily futures only");
        public OptionChainSnapshotResult TryGetSnapshot(OptionChainSnapshotRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            return new(OptionChainSnapshotOutcome.Rejected, "REPLAY.NO_COVERAGE: ES/Daily futures only");
        }
    }
}
