using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Application.MarketData.Subscriptions;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.MarketData.Contracts.Ticker;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

/// <summary>File-backed realization of normal committed business intent. It
/// acknowledges only validated ES routes already backed by this run's real native
/// book. It creates no authority, preparation, price or temporary discovery lease.
/// Authority/compaction remains owned by the existing durable intent store.</summary>
public sealed class ReplayEsCommittedSubscriptions : IReplayClockBinding, IDisposable
{
    readonly ReplayTimeProvider clock;
    readonly ReplayCausalBarrier barrier;
    readonly IDurableSubscriptionIntentStore store;
    readonly ICompositionRoutePlanStore plans;
    readonly IRustMarketDataApplicationServices market;
    readonly FuturesContractV3ReadModel contract;
    readonly Func<bool> businessReady;
    readonly SemaphoreSlim serial = new(1, 1);
    readonly TickerStreamOwner streamOwner;
    bool installed;
    public TimeProvider BusinessClock => clock;

    public bool UsesIntentStore(IDurableSubscriptionIntentStore candidate) => ReferenceEquals(store, candidate);

    public ReplayEsCommittedSubscriptions(ReplayTimeProvider clock, ReplayCausalBarrier barrier,
        IDurableSubscriptionIntentStore store, ICompositionRoutePlanStore plans, IRustMarketDataApplicationServices market,
        FuturesContractV3ReadModel contract, Func<bool> businessReady)
    {
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        this.barrier = barrier ?? throw new ArgumentNullException(nameof(barrier));
        this.store = store ?? throw new ArgumentNullException(nameof(store)); this.plans = plans ?? throw new ArgumentNullException(nameof(plans));
        this.market = market ?? throw new ArgumentNullException(nameof(market)); this.contract = contract ?? throw new ArgumentNullException(nameof(contract));
        this.businessReady = businessReady ?? throw new ArgumentNullException(nameof(businessReady));
        if (market is not IReplayClockBinding binding || !ReferenceEquals(binding.BusinessClock, clock)
            || contract.Symbol != "ES" || contract.MultiplierValue != 50 || contract.TickSize != .25m)
            throw new ArgumentException("Realization requires the exact replay market owner and qualified ES economics.");
        streamOwner = new("BacktestingCommittedIntent", clock.Identity.RunId.ToString("N"), clock.WorkerGenerationId.ToString("N"));
    }

    public async Task<DurableRealization?> ReconcileAsync(CancellationToken token)
    {
        if (businessReady()) RequireFrame();
        await serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var snapshot = DurableSubscriptionContract.Freeze(await store.ReadAsync("IFM", "GLBX.MDP3", token).ConfigureAwait(false));
            if (snapshot.Scope != "IFM" || snapshot.Dataset != "GLBX.MDP3") throw new InvalidDataException("REPLAY.SUBSCRIPTIONS.FOREIGN_SCOPE");
            var leases = snapshot.Authorities.SelectMany(a => a.Leases).ToArray();
            if (!businessReady())
            {
                // Startup may inspect an empty fresh store. It cannot realize
                // business ownership before the startup barrier is released.
                return new(snapshot.Revision, clock.WorkerGenerationId, leases.Length == 0 && market.IsDatabentoFeedUp());
            }
            RequireFrame();
            if (snapshot.Authorities.Any(a => a.Status == DurableAuthorityStatus.Unknown))
                return new(snapshot.Revision, clock.WorkerGenerationId, false);
            foreach (var ticker in leases.Select(l => l.Ticker).Distinct())
            {
                if (ticker.ProviderScope != "Databento" || ticker.Dataset != "GLBX.MDP3" || ticker.Schema != "mbp-1"
                    || ticker.AssetKind != SubscriptionAssetKind.Futures || ticker.ContractId != contract.ContractId
                    || ticker.UnderlyingContractId is not null || ticker.PricingPlanId is null)
                    throw new ReplayNoCoverageException("CommittedEsSubscriptionRoute");
                var plan = await plans.ReadAsync(ticker.PricingPlanId, token).ConfigureAwait(false)
                    ?? throw new ReplayNoCoverageException("CommittedEsRoutePlan");
                plan.Validate();
                if (plan.PlanId != ticker.PricingPlanId || !plan.Options.IsEmpty || plan.Futures.Length != 1 || plan.NativeFutures.Length != 1)
                    throw new InvalidDataException("REPLAY.SUBSCRIPTIONS.PLAN_NOT_ES_OUTRIGHT");
                var future = plan.Futures[0]; var native = plan.NativeFutures[0];
                if (future.ContractId != contract.ContractId || future.Root != "ES" || future.Dataset != "GLBX.MDP3"
                    || future.Currency != "USD" || future.Multiplier != 50 || future.TickSize != .25m
                    || future.DefinitionDigest != contract.DefinitionDigest || future.Exchange != contract.Exchange
                    || native.DomainContractId != contract.ContractId || native.ProviderContractName != contract.LocalSymbol
                    || native.Dataset != "GLBX.MDP3")
                    throw new InvalidDataException("REPLAY.SUBSCRIPTIONS.PLAN_SOURCE_MISMATCH");
            }
            if (!market.IsDatabentoFeedUp()) return new(snapshot.Revision, clock.WorkerGenerationId, false);
            if (leases.Length > 0)
            {
                if (!await market.StartStreamingFuturesTickDataAsync(contract.ContractId, streamOwner).ConfigureAwait(false))
                    return new(snapshot.Revision, clock.WorkerGenerationId, false);
                installed = true;
            }
            else if (installed)
            {
                if (!await market.StopStreamingFuturesTickDataAsync(contract.ContractId, streamOwner).ConfigureAwait(false))
                    return new(snapshot.Revision, clock.WorkerGenerationId, false);
                installed = false;
            }
            // Concurrent committed changes cannot be mistaken for delivery of
            // this snapshot. Retain pending work and reconcile the new revision.
            var latest = DurableSubscriptionContract.Freeze(await store.ReadAsync("IFM", "GLBX.MDP3", token).ConfigureAwait(false));
            if (!JsonSerializer.SerializeToUtf8Bytes(snapshot).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(latest)))
                return new(snapshot.Revision, clock.WorkerGenerationId, false);
            foreach (var pending in await store.ReadPendingOutboxAsync("IFM", "GLBX.MDP3", 100, token).ConfigureAwait(false))
                if (pending.Revision <= snapshot.Revision && !await store.AcknowledgeOutboxAsync("IFM", "GLBX.MDP3", pending.TransitionId, token).ConfigureAwait(false))
                    throw new IOException("REPLAY.SUBSCRIPTIONS.ACKNOWLEDGEMENT_NOT_COMMITTED");
            return new(snapshot.Revision, clock.WorkerGenerationId, true);
        }
        finally { serial.Release(); }
    }
    void RequireFrame()
    {
        if (clock.ReplayFrameId is not { } frame) throw new InvalidOperationException("REPLAY.SUBSCRIPTIONS.ADMITTED_FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity, frame);
    }
    public void Dispose() => serial.Dispose();
}
