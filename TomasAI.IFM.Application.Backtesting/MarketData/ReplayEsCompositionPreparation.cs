using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento.Workers;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.MarketData.Contracts.Pricing;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

/// <summary>Reuses the normal coherent snapshot validator and immutable
/// preparation writer over the actual file-backed ES book. No option discovery,
/// Treasury request, replacement quote or synthetic preparation is introduced.</summary>
public sealed class ReplayEsCompositionPreparation : IReplayClockBinding
{
    readonly ReplayTimeProvider clock;
    readonly ReplayCausalBarrier barrier;
    readonly ReplayFuturesApplicationServices market;
    readonly ICompositionPreparationStore preparations;
    readonly ICompositionRoutePlanStore plans;
    readonly FuturesContractV3ReadModel contract;
    readonly DateOnly date;
    readonly Func<bool> businessReady;
    public TimeProvider BusinessClock => clock;

    public ReplayEsCompositionPreparation(ReplayTimeProvider clock, ReplayCausalBarrier barrier, ReplayFuturesApplicationServices market,
        ICompositionPreparationStore preparations, ICompositionRoutePlanStore plans, FuturesContractV3ReadModel contract,
        DateOnly date, Func<bool> businessReady)
    {
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock)); this.barrier = barrier ?? throw new ArgumentNullException(nameof(barrier));
        this.market = market ?? throw new ArgumentNullException(nameof(market)); this.preparations = preparations ?? throw new ArgumentNullException(nameof(preparations));
        this.plans = plans ?? throw new ArgumentNullException(nameof(plans)); this.contract = contract ?? throw new ArgumentNullException(nameof(contract));
        this.date = date; this.businessReady = businessReady ?? throw new ArgumentNullException(nameof(businessReady));
        if (!ReferenceEquals(((IReplayClockBinding)market).BusinessClock, clock) || date == default || contract.Symbol != "ES"
            || contract.MultiplierValue != 50 || contract.TickSize != .25m || contract.LastTradingUtc is null || contract.DefinitionDigest is not { Length: 64 })
            throw new ArgumentException("Exact run market ownership and qualified ES source metadata are required.");
    }

    public async Task<CompositionPreparationResult> PrepareAsync(CompositionPreparationKey key, CompositionMarketDataPlan plan,
        string horizon, DateTimeOffset deadline, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(plan); CompositionPreparationService.ValidateKey(key);
        if (!businessReady() || clock.ReplayFrameId is not { } frame)
            throw new InvalidOperationException("REPLAY.COMPOSITION.ADMITTED_BUSINESS_FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity, frame);
        var existing = await preparations.ReadAsync(key, token).ConfigureAwait(false);
        if (existing is not null)
        {
            CompositionPreparationService.Validate(existing);
            return existing.Request.GenerationId != clock.WorkerGenerationId ? Failure("Recovering")
                : existing.Snapshot.ValidUntilUtc <= clock.GetUtcNow() ? Failure("AcceptedSnapshotExpired") : new(existing, null);
        }
        var expected = Definition(contract);
        if (plan.SchemaVersion != 1 || plan.Dataset != "GLBX.MDP3" || plan.Root != "ES" || plan.ValueDate != date
            || !plan.ScopeComplete || plan.IncludeOptions || !plan.Options.IsEmpty || plan.Futures.Length != 1
            || plan.Futures[0] != expected || horizon != "Daily" || deadline.Offset != TimeSpan.Zero || deadline <= clock.GetUtcNow()
            || plan.Calendar is not null || plan.Publication is not null || plan.Conversion is not null)
            return Failure("CompositionUniverseUnqualified");
        var route = new DatasetSubscriptionContract { DomainContractId = contract.ContractId, ProviderContractName = contract.LocalSymbol,
            AssetTypeId = AssetTypeId.Futures, RootSymbol = "ES", Dataset = "GLBX.MDP3" };
        var reconstruction = new CompositionRoutePlan(1, "", "GLBX.MDP3", default, [], [expected], [route], null, null, null).Seal();
        reconstruction.Validate(); await plans.SaveAsync(reconstruction, token).ConfigureAwait(false);
        var snapshotId = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(':', "IFM.Backtesting.Composition.v1",
            key.WorkflowId.ToString("N"), key.InputRevision.ToString(System.Globalization.CultureInfo.InvariantCulture), key.InputSha256,
            clock.WorkerGenerationId.ToString("N")))).AsSpan(0, 16));
        var request = new CompositionSnapshotRequest(snapshotId, reconstruction.PlanId, horizon, clock.WorkerGenerationId,
            clock.GetUtcNow(), deadline, false, Futures: [expected]);
        var capture = new MarketCompositionSnapshotProvider(new Source(market, expected, clock), clock);
        return await new CompositionPreparationService(new Capture(capture), preparations, clock)
            .PrepareAsync(key, "GLBX.MDP3", request, token).ConfigureAwait(false);
    }

    public static CompositionFutureDefinition Definition(FuturesContractV3ReadModel contract)
        => new(contract.ContractId, contract.Symbol, contract.Dataset!, contract.Exchange, contract.Currency,
            contract.LastTradingUtc ?? throw new ReplayNoCoverageException("EsLastTradingTime"), contract.MultiplierValue ?? 0,
            contract.TickSize ?? 0, contract.DefinitionDigest!);
    static CompositionPreparationResult Failure(string code) => new(null, new(code, "CompositionPreparation", "", "Complete ES/Daily replay market evidence is unavailable."));

    sealed class Source(ReplayFuturesApplicationServices market, CompositionFutureDefinition definition, ReplayTimeProvider clock) : ICompositionMarketSource
    {
        public Task<CompositionMarketPage> ReadAsync(CompositionSnapshotRequest request, string? continuation, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (continuation is not null || request.GenerationId != clock.WorkerGenerationId || request.Futures.Length != 1
                || request.Futures[0] != definition || !market.GetFuturesMarketHealth(definition.ContractId).Healthy
                || !market.TryGetLastTickPrice(definition.ContractId, out var snapshot) || snapshot.Quote is not { BidPrice: { } bid, AskPrice: { } ask } quote)
                throw new CompositionMarketSourceException("QuoteUnavailable");
            var observed = new OptionPricingQuote(definition.ContractId, bid, ask, quote.BidSize, quote.AskSize,
                quote.EventTimestamp, quote.ReceiveTimestamp, quote.SourceSequence, clock.WorkerGenerationId);
            return Task.FromResult(new CompositionMarketPage(request.ScopeId, clock.WorkerGenerationId, 1,
                [new(definition.ContractId, observed, null, null, null, null, definition)], null));
        }
    }
    sealed class Capture(IMarketCompositionSnapshotProvider provider) : ICompositionMarketDataApi
    {
        public Task<CompositionSnapshotResult> CaptureAsync(string dataset, CompositionSnapshotRequest request, CancellationToken token)
            => dataset == "GLBX.MDP3" ? provider.CaptureAsync(request, token) : throw new ReplayNoCoverageException("CompositionDataset");
        public Task<WorkerOptionChainResult> AcquireAsync(string dataset, WorkerOptionChainRequest request, CancellationToken token)
            => throw new ReplayNoCoverageException("OptionDiscovery");
        public Task<WorkerOptionChainResult> ReleaseAsync(string dataset, WorkerOptionChainRelease request, CancellationToken token)
            => throw new ReplayNoCoverageException("OptionDiscovery");
    }
}
