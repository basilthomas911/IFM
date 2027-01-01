using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.MarketData.Contracts.LastPrice;
using TomasAI.IFM.Shared.MarketData.Contracts.Ticker;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

/// <summary>Closed futures application adapter over genuine prepared native metadata
/// and native replay publications. It has no provider factory or network fallback.
/// Constructing it neither qualifies indicator seeds nor starts replay/business work.</summary>
public sealed partial class ReplayFuturesApplicationServices : ReplayApplicationServicesBase, TomasAI.IFM.Shared.EventModelActor.Contracts.IReplayClockBinding
{
    readonly object sync = new();
    IReadOnlyDictionary<string, uint> instruments;
    ReplayMarketState market;
    readonly ReplayTimeProvider clock;
    DateOnly date;
    readonly TimeSpan maximumQuoteAge;
    readonly Dictionary<string, FuturesContractV3ReadModel> contracts;
    readonly IReadOnlyDictionary<string,int> processIds;
    readonly Func<string,bool> processRunning;
    readonly HashSet<(string Contract, TickerStreamOwner? Owner)> streams = [];
    // 0 prepared, 1 started, 2 stopped. Only a validated owner session transition may replace a stopped date.
    int lifecycle;
    ITradeStrategySymbolCatalog? productCatalog;
    DatasetWorkerAdmissionRegistry? admissionRegistry;
    readonly Dictionary<string, DatasetWorkerAdmission> admissions = new(StringComparer.Ordinal);
    TimeProvider TomasAI.IFM.Shared.EventModelActor.Contracts.IReplayClockBinding.BusinessClock => clock;

    public void BindProductCatalog(ITradeStrategySymbolCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        lock(sync)
        {
            if(lifecycle!=0||productCatalog is not null)throw new InvalidOperationException("REPLAY.PRODUCT_CATALOG_BINDING_FENCED");
            productCatalog=catalog;
        }
    }

    public override Task<TomasAI.IFM.Shared.EventSourcing.ServiceResult<TradeStrategySymbolReadModel[]>> GetTradeStrategySymbolsAsync(
        TomasAI.IFM.Domain.Reference.Shared.ViewModels.TradeStrategyFamilyType family,CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ITradeStrategySymbolCatalog source;
        lock(sync)
        {
            if(lifecycle==2)throw new InvalidOperationException("REPLAY.FEED_LIFECYCLE_FENCED");
            source=productCatalog??throw new ReplayNoCoverageException("RunOwnedProductCatalog");
        }
        return source.GetAsync(family,cancellationToken);
    }

    public ReplayFuturesApplicationServices(NativeContractCatalog catalog, ReplayMarketState market,
        ReplayTimeProvider clock, DateOnly valueDate, TimeSpan maximumQuoteAge,IReadOnlyDictionary<string,int>? processIds=null,Func<string,bool>? processRunning=null)
        : this(catalog.Definitions.Keys.ToDictionary(id => id, id => catalog.FindFutures(id)
            ?? throw new ReplayNoCoverageException("ConfiguredFuture:" + id), StringComparer.Ordinal),
            catalog.Definitions.ToDictionary(pair => pair.Key, pair => pair.Value.Instrument, StringComparer.Ordinal), market, clock, valueDate, maximumQuoteAge,processIds,processRunning) { }

    public ReplayFuturesApplicationServices(IReadOnlyDictionary<string, FuturesContractV3ReadModel> configuredContracts,
        IReadOnlyDictionary<string, uint> instruments, ReplayMarketState market,
        ReplayTimeProvider clock, DateOnly valueDate, TimeSpan maximumQuoteAge,IReadOnlyDictionary<string,int>? processIds=null,Func<string,bool>? processRunning=null)
    {
        ArgumentNullException.ThrowIfNull(configuredContracts); ArgumentNullException.ThrowIfNull(instruments);
        this.instruments = instruments.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        this.market = market ?? throw new ArgumentNullException(nameof(market));
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock)); date = valueDate;
        if (valueDate == default) throw new ArgumentException("A replay value date is required.", nameof(valueDate));
        if (maximumQuoteAge <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(maximumQuoteAge));
        this.maximumQuoteAge = maximumQuoteAge;
        market.RequireBinding(clock, valueDate);
        contracts = configuredContracts.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        if (this.instruments.Count != contracts.Count || contracts.Keys.Any(id => !this.instruments.TryGetValue(id, out var value) || value == 0))
            throw new ReplayNoCoverageException("QualifiedEsInstrumentMapping");
        if (contracts.Count is < 1 or > 16 || contracts.Any(pair => pair.Key != pair.Value.ContractId) || contracts.Values.Any(c => c.Currency != "USD"
            || c.MultiplierValue is not > 0 || c.TickSize is not > 0 || c.SchemaVersion < 1 || string.IsNullOrWhiteSpace(c.EvidenceId)
            || c.Symbol is not ("ES" or "VX") || c.Symbol == "ES" && (c.Dataset != "GLBX.MDP3" || c.MultiplierValue != 50 || c.TickSize != .25m)
            || c.Symbol == "VX" && c.Dataset != "XCBF.PITCH"))
            throw new ReplayNoCoverageException("QualifiedFuturesContractEconomics");
        this.processIds=contracts.Values.Select(contract=>contract.Dataset!).Distinct(StringComparer.Ordinal).ToDictionary(dataset=>dataset,
            dataset=>processIds is null?Environment.ProcessId:processIds.GetValueOrDefault(dataset),StringComparer.Ordinal);
        this.processRunning=processRunning??(dataset=>this.processIds.GetValueOrDefault(dataset)==Environment.ProcessId);
    }

    /// <summary>Binds the exact admission already committed by the supervised replay owner.
    /// A removed/replaced admission cannot continue qualifying an old native book.</summary>
    public void BindDatasetAdmission(DatasetWorkerAdmissionRegistry registry, DatasetWorkerAdmission identity)
    {
        ArgumentNullException.ThrowIfNull(registry);
        lock (sync)
        {
            if (lifecycle == 2 || !contracts.Values.Any(c => c.Dataset == identity.Dataset) || identity.ValueDate != date
                || admissionRegistry is not null && !ReferenceEquals(admissionRegistry, registry)
                || identity.WorkerInstanceId != clock.Identity.RunId || identity.GenerationId != clock.WorkerGenerationId
                || identity.ManifestRevision < 1 || !registry.TryGet(identity.Dataset, out var current) || current != identity)
                throw new InvalidOperationException("REPLAY.FEED_ADMISSION_IDENTITY_FENCED");
            admissionRegistry = registry; admissions[identity.Dataset] = identity;
        }
    }

    internal bool IsStoppedForSession(DateOnly expectedDate)
    { lock(sync) return lifecycle==2&&date==expectedDate; }

    internal void ReplaceStoppedSession(IReadOnlyDictionary<string,FuturesContractV3ReadModel> nextContracts,
        IReadOnlyDictionary<string,uint> nextInstruments,ReplayMarketState nextMarket,DateOnly nextDate,
        ReplayCausalBarrier barrier,ReplayCausalBarrier.Work frame)
    {
        frame.RequireOwner(barrier);barrier.RequireFrame(clock.Identity,frame.FrameId);
        if(clock.ReplayFrameId!=frame.FrameId)throw new InvalidOperationException("REPLAY.SESSION.API_FRAME_FENCED");
        var validated=new ReplayFuturesApplicationServices(nextContracts,nextInstruments,nextMarket,clock,nextDate,maximumQuoteAge);
        lock(sync)
        {
            if(lifecycle!=2||nextDate<=date||streams.Count!=0)throw new InvalidOperationException("REPLAY.SESSION.OLD_FEED_MUST_BE_STOPPED");
            instruments=validated.instruments;market=nextMarket;date=nextDate;
            contracts.Clear();foreach(var pair in validated.contracts)contracts.Add(pair.Key,pair.Value);
            admissionRegistry=null;admissions.Clear();
            lifecycle=0;
        }
    }

    FuturesContractV3ReadModel RequireContract(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return contracts.GetValueOrDefault(id) ?? throw new ReplayNoCoverageException("FuturesContract:" + id);
    }
    internal void PublishPreparedUniverse(IReadOnlyList<FuturesContractV3ReadModel> prepared)
    {
        lock (sync)
        {
            if (lifecycle == 2 || prepared.Count != contracts.Count || prepared.Select(value => value.ContractId).Distinct().Count() != prepared.Count
                || prepared.Any(value => !contracts.TryGetValue(value.ContractId, out var original)
                    || value with { OnTheRun = original.OnTheRun, Rollover = original.Rollover } != original))
                throw new InvalidDataException("REPLAY.UNIVERSE.COMMITTED_REFERENCE_MISMATCH");
            foreach (var value in prepared) contracts[value.ContractId] = value;
        }
    }
    public override Task<FuturesContractV3ReadModel?> GetFuturesContractAsync(string futuresContractId)
        => Task.FromResult<FuturesContractV3ReadModel?>(RequireContract(futuresContractId));
    public override Task<FuturesContractV3ReadModel[]> GetFuturesContractsAsync(string[] futuresContractIds)
    {
        ArgumentNullException.ThrowIfNull(futuresContractIds);
        if (futuresContractIds.Length > 16) throw new ArgumentOutOfRangeException(nameof(futuresContractIds));
        return Task.FromResult(futuresContractIds.Select(RequireContract).ToArray());
    }
    public override bool TryGetMarketInstrumentId(string contractId, out uint marketInstrumentId)
    { RequireContract(contractId); return instruments.TryGetValue(contractId, out marketInstrumentId); }
    public override bool TryGetOnTheRunFuturesContract(string symbol, out FuturesContractV3ReadModel contract)
    {
        // Optional context discovery uses the Try contract. Required direct
        // reference/quote reads remain explicit NoCoverage failures.
        if (symbol is not ("ES" or "VX")) { contract = null!; return false; }
        var candidates = contracts.Values.Where(c => c.Symbol == symbol && c.OnTheRun && c.LastTradeDate >= date).Take(2).ToArray();
        if(candidates.Length==0){contract=null!;return false;}
        if (candidates.Length != 1) throw new ReplayNoCoverageException("UniqueOnTheRun:" + symbol);
        contract = candidates[0]; return true;
    }
    public override bool TryGetFuturesTermStructureContracts(string symbol, out FuturesTermStructureContracts termStructure)
    {
        if (symbol is not ("ES" or "VX")) throw new ReplayNoCoverageException("TermStructure:" + symbol);
        var ordered = contracts.Values.Where(c => c.Symbol == symbol && c.LastTradeDate >= date).OrderBy(c => c.LastTradeDate).Take(2).ToArray();
        if (ordered.Length != 2) { termStructure = default; return false; }
        termStructure = new(ordered[0], ordered[1]); return true;
    }
    public override Task<bool> UpdateOnTheRunFuturesContractAsync(string symbol, DateOnly valueDate,
        CancellationToken cancellationToken = default, bool forceProviderRefresh = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (valueDate != date || forceProviderRefresh) throw new ReplayNoCoverageException("HistoricalContractRefresh");
        return Task.FromResult(TryGetOnTheRunFuturesContract(symbol, out _));
    }
    public override IFuturesLastPriceReader GetFuturesLastPriceReader(string futuresContractId)
    { RequireContract(futuresContractId); return market.GetFuturesReader(futuresContractId); }
    public override bool TryGetLastTickPrice(string contractId, out FuturesMarketPriceSnapshot snapshot)
    { RequireContract(contractId); lock (sync) { snapshot = default; return lifecycle == 1 && market.TryGetMarketPrice(contractId, out snapshot); } }
    public override bool TryGetFuturesSessionStatistics(string contractId, out FuturesSessionStatisticsSnapshot snapshot)
    { RequireContract(contractId); lock (sync) { snapshot = default; return lifecycle == 1 && market.TryGetSessionStatistics(contractId, out snapshot); } }
    public override Task<decimal?> GetFuturesPriceAsync(string futuresContractId)
        => Task.FromResult(TryGetLastTickPrice(futuresContractId, out var row) ? row.Trade?.LastPrice : null);

    public override Task StartAsync(DateOnly valueDate, Func<Guid, int, string, Task>? errorMessageHandler = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (sync)
        {
            if (lifecycle == 2 || valueDate != date) throw new InvalidOperationException("REPLAY.FEED_LIFECYCLE_FENCED");
            // Bootstrap must prime the native read view from genuine initial history
            // before this signal. No fabricated first quote or Healthy default.
            foreach (var contract in contracts.Keys)
                if (!market.TryGetMarketPrice(contract, out var snapshot) || !Usable(snapshot)
                    || !market.TryGetSessionStatistics(contract, out _))
                    throw new ReplayNoCoverageException("InitialNativeMarketState:" + contract);
            lifecycle = 1; return Task.CompletedTask;
        }
    }
    public override Task StopAsync(DateOnly valueDate)
    {
        lock (sync)
        {
            if (valueDate != date) throw new InvalidOperationException("REPLAY.FEED_VALUE_DATE_FENCED");
            lifecycle = 2; streams.Clear(); market.Dispose(); return Task.CompletedTask;
        }
    }
    public override ValueTask DisposeAsync() { lock (sync) { lifecycle = 2; streams.Clear(); market.Dispose(); } return ValueTask.CompletedTask; }
    public override MarketDataFeedRuntimeStatusReadModel GetRuntimeStatus()
    {
        lock (sync) return new() { IsRunning = lifecycle == 1, ActiveValueDate = lifecycle == 1 ? date : null,
            ObservedAtUtc = clock.GetUtcNow(), EnabledOptionTrades = [], OptionSubscriptionsVerified = false };
    }
    public MarketDataBackendStatus CaptureBackendStatus()
    {
        lock (sync)
        {
            var running = lifecycle == 1;
            var rows = contracts.Values.GroupBy(c => c.Dataset, StringComparer.Ordinal).Select(group =>
            {
                var owned=admissions.TryGetValue(group.Key!,out var owner);
                // Dataset ownership/liveness and individual execution-quote freshness are separate.
                // A quiet book must not revoke the very admission needed to process its next source frame.
                var admitted=owned&&admissionRegistry is not null&&admissionRegistry.TryGet(group.Key!,out var current)&&current==owner;
                var healthy=running&&admitted&&processRunning(group.Key!)&&group.All(c=>market.TryGetMarketPrice(c.ContractId,out var row)&&ValidBook(row));
                return new MarketDataDatasetStatus("Futures", group.Key!, owned?owner.WorkerInstanceId:Guid.Empty, owned?owner.GenerationId:clock.WorkerGenerationId,
                    processIds.GetValueOrDefault(group.Key!), running, healthy, healthy ? "Healthy" : running ? "AwaitingUsableNativeBook" : "PreparedStopped",
                    healthy ? null : "The native replay dataset book/feed has not qualified.", running ? date : null,
                    ManifestRevision:owned?owner.ManifestRevision:0,ChangedAtUtc: clock.GetUtcNow());
            }).ToArray();
            return new(running, running ? date : null, rows, clock.WorkerGenerationId,
                RecoveryOwnership: MarketDataRecoveryOwnership.FileReplay);
        }
    }
    public bool AuthenticatedNativeChildrenAlive
    {
        get{lock(sync)return lifecycle!=2&&contracts.Values.Select(value=>value.Dataset!).Distinct(StringComparer.Ordinal)
            .All(dataset=>processIds.GetValueOrDefault(dataset)>0&&processRunning(dataset));}
    }
    public override FuturesMarketHealthSnapshot GetFuturesMarketHealth(string contractId)
    {
        RequireContract(contractId);
        lock (sync)
        {
            var available = lifecycle == 1 && market.TryGetMarketPrice(contractId, out var snapshot) && Usable(snapshot);
            var sequence = market.TryGetMarketPrice(contractId, out var current)
                ? Math.Max(current.Quote?.SourceSequence ?? 0, current.Trade?.SourceSequence ?? 0) : 0;
            var hasAdmission = admissions.TryGetValue(contracts[contractId].Dataset!, out var identity);
            var admitted = hasAdmission && admissionRegistry is { } registry
                && registry.TryGet(identity!.Dataset, out var admittedNow) && admittedNow == identity
                && identity.ValueDate == date;
            var generation = admitted
                ? $"{identity!.Dataset}|{identity.WorkerInstanceId:N}|{identity.GenerationId:N}|{identity.ManifestRevision}" : "";
            return new(lifecycle == 1, available && admitted&&processRunning(contracts[contractId].Dataset!), generation,
                lifecycle == 1 ? date : null, clock.GetUtcNow(), sequence);
        }
    }
    public override bool IsDatabentoFeedUp(TimeSpan? timeout = default)
    { lock (sync) return lifecycle == 1 && contracts.Keys.All(c => market.TryGetMarketPrice(c, out var row) && Usable(row)); }

    bool Usable(FuturesMarketPriceSnapshot row) => ValidBook(row)&&clock.GetUtcNow()-row.Quote!.Value.EventTimestamp<=maximumQuoteAge;
    bool ValidBook(FuturesMarketPriceSnapshot row) => row.Quote is { BidPrice: > 0, AskPrice: > 0, BidSize: > 0, AskSize: > 0 } quote
        && quote.BidPrice <= quote.AskPrice && row.Trade is { LastPrice: > 0 }
        && quote.EventTimestamp <= clock.GetUtcNow() && quote.ReceiveTimestamp <= clock.GetUtcNow();
    public override bool IsTickDataStreamActive(string contractId)
    { RequireContract(contractId); lock (sync) return lifecycle == 1 && streams.Any(s => s.Contract == contractId); }
    public override Task<bool> StartStreamingFuturesTickDataAsync(string futuresContractId, TickerStreamOwner? owner = default)
    {
        RequireContract(futuresContractId);
        lock (sync)
        {
            if (lifecycle == 2) throw new InvalidOperationException("REPLAY.FEED_LIFECYCLE_FENCED");
            if (!streams.Contains((futuresContractId, owner)) && streams.Count >= 256)
                throw new InvalidOperationException("REPLAY.SUBSCRIPTION_CAPACITY");
            streams.Add((futuresContractId, owner)); return Task.FromResult(true);
        }
    }
    public override Task<bool> StopStreamingFuturesTickDataAsync(string futuresContractId, TickerStreamOwner? owner = default)
    { RequireContract(futuresContractId); lock (sync) { streams.Remove((futuresContractId, owner)); return Task.FromResult(true); } }
}
