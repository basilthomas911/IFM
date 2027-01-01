using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using TomasAI.IFM.Framework.TradeBroker.Contracts;

namespace TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

/// <summary>One synchronized synthetic ledger shared by order execution and account ports.</summary>
public sealed partial class EmulatorLedger
{
    private static readonly EmulatorFaultProfile NoFaults = new();
    private readonly System.Threading.Lock _sync = new();
    private readonly EmulatorScenario _scenario;
    private readonly IEmulatorClock _clock;
    private readonly IEmulatorLedgerStore _store;
    private readonly Dictionary<string, OrderState> _orders = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, (string Hash, FrameworkDispatchReceipt Receipt)> _operations = [];
    private readonly Dictionary<string, FrameworkAccountPosition> _positions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EmulatorQuote> _latestQuotes = new(StringComparer.Ordinal);
    private readonly List<EmulatorJournalEntry> _journal = [];
    private readonly List<FrameworkBrokerObservation> _observations = [];
    // Hints may coalesce; the committed observation journal is the authoritative pending queue.
    private readonly Channel<bool> _orderEvents = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    { SingleReader = true, FullMode = BoundedChannelFullMode.DropWrite, AllowSynchronousContinuations = false });
    // Account observations are latest-state wakeups; every money/order fact remains in the committed journal.
    private readonly Channel<bool> _accountEvents = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    { SingleReader = true, FullMode = BoundedChannelFullMode.DropWrite, AllowSynchronousContinuations = false });
    private decimal _cash;
    private long _sequence;
    private long _generation = 1;
    private EmulatorFaultProfile Faults => _scenario.Faults ?? NoFaults;

    public EmulatorLedger(EmulatorScenario scenario, IEmulatorClock clock)
        : this(scenario, clock, new InMemoryEmulatorLedgerStore()) { }

    readonly IEmulatorObservationCommitTracker? observationCommitTracker;
    public EmulatorLedger(EmulatorScenario scenario, IEmulatorClock clock, IEmulatorLedgerStore store,
        IEmulatorObservationCommitTracker? observationCommitTracker = null)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(clock);
        if (string.IsNullOrWhiteSpace(scenario.IsolationScope)) throw new ArgumentException("Ledger isolation scope is required.", nameof(scenario));
        if (string.IsNullOrWhiteSpace(scenario.AccountAlias)) throw new ArgumentException("Account alias is required.", nameof(scenario));
        if (scenario.StartingCash < 0 || scenario.PerLegCommission < 0 ||
            scenario.MaximumQuoteAge <= TimeSpan.Zero || scenario.MaximumStrategyUnitsPerFill <= 0)
            throw new ArgumentOutOfRangeException(nameof(scenario));
        var historical = clock as IBacktestingEmulatorClock;
        var stoneX=scenario.CapitalPolicyVersion==EmulatorScenario.StoneXPolicyVersion;
        if (scenario.ResearchCostProfileVersion is not null || scenario.ResearchSessionDate is not null || scenario.ModeledExecutionCostPerContractSideUsd != 0)
        {
            if (scenario.ResearchCostProfileVersion != ResearchIbkrCostProfile.Version || scenario.ResearchSessionDate is not {} researchDate ||
                scenario.ModeledExecutionCostPerContractSideUsd != ResearchIbkrCostProfile.SlippagePerSideUsd ||
                scenario.PerLegCommission != ResearchIbkrCostProfile.FeePerSide(researchDate) ||
                historical is null || scenario.CapitalPolicyVersion is not null || scenario.Currency != "USD" ||
                scenario.FuturesCashPolicy != EmulatorFuturesCashPolicies.IntradayEsVariationMargin || scenario.ReplaySlippageTicks != 0)
                throw new ArgumentException("Research IBKR requires its explicit historical date, frozen fees and separate modeled expense; embedded slippage is forbidden.", nameof(scenario));
        }
        if(scenario.CapitalPolicyVersion is not null && (!stoneX || scenario.Currency!="USD" || scenario.PerLegCommission!=2.19m ||
            scenario.FuturesCashPolicy!=EmulatorFuturesCashPolicies.IntradayEsVariationMargin || scenario.IntradayFuturesMarginPerContractUsd!=1450m ||
            scenario.ReplaySlippageTicks!=1 || !scenario.RequirePublishedMarketQuotes || scenario.MaximumStrategyUnitsPerFill!=int.MaxValue || scenario.Faults is not null))
            throw new ArgumentException("StoneX paper profile requires its explicit capped USD ES economics and atomic published-quote fills.",nameof(scenario));
        if (scenario.ReplaySlippageTicks is < 0 or > 1000 || scenario.ReplayBrokerResponseLatency < TimeSpan.Zero
            || scenario.ReplayBrokerResponseLatency > TimeSpan.FromMinutes(1)
            || (scenario.ReplaySlippageTicks != 0 || scenario.ReplayBrokerResponseLatency > TimeSpan.Zero) && historical is null && !stoneX
            || scenario.ReplayBrokerResponseLatency > TimeSpan.Zero && clock is not IBacktestingBrokerResponseScheduler)
            throw new ArgumentException("Explicit replay execution settings require the owned historical broker scheduler.", nameof(scenario));
        if (scenario.FuturesCashPolicy is not (EmulatorFuturesCashPolicies.LegacyPrincipal or EmulatorFuturesCashPolicies.IntradayEsVariationMargin)
            || scenario.FuturesCashPolicy == EmulatorFuturesCashPolicies.IntradayEsVariationMargin
                && (historical is null && !stoneX || scenario.IntradayFuturesMarginPerContractUsd is not > 0)
            || scenario.FuturesCashPolicy == EmulatorFuturesCashPolicies.LegacyPrincipal && scenario.IntradayFuturesMarginPerContractUsd is not null)
            throw new ArgumentException("Explicit run-owned intraday ES cash policy and positive margin are required; legacy ledgers keep their original economics.", nameof(scenario));
        if (observationCommitTracker is not null && historical is null)
            throw new ArgumentException("Replay observation tracking requires a Backtesting clock.", nameof(observationCommitTracker));
        if (observationCommitTracker is not null) observationCommitTracker.VerifyOwner(historical!, scenario.AccountAlias);
        this.observationCommitTracker = observationCommitTracker;
        var historicalScope = historical is { RunId: var run, RunGeneration: > 0 } && run != Guid.Empty
            ? "backtesting/" + run.ToString("N") + "/" + historical.RunGeneration.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        if (historical is not null && (historicalScope is null || historical.IsolationScope != historicalScope ||
            scenario.IsolationScope != historicalScope || !scenario.RequirePublishedMarketQuotes || scenario.Faults is not null))
            throw new ArgumentException("Backtesting requires its matching run ledger scope, original published quotes and no fault injection.", nameof(scenario));
        if (scenario.IsolationScope.StartsWith("backtesting/", StringComparison.Ordinal) && historical is null)
            throw new ArgumentException("Backtesting requires an explicitly identified historical clock.", nameof(clock));
        if (scenario.RequirePublishedMarketQuotes && (scenario.Faults is not null || clock is not SystemEmulatorClock && historical is null))
            throw new ArgumentException("Development trading requires the system clock and disables fault injection.", nameof(scenario));
        _scenario = scenario;
        _clock = clock;
        _store = store;
        _cash = scenario.StartingCash;
        var checkpoint = store.Load();
        if (checkpoint is not null)
        {
            if (checkpoint.IsolationScope != scenario.IsolationScope || checkpoint.AccountAlias != scenario.AccountAlias)
                throw new InvalidDataException("Emulator checkpoint scope/account mismatch. Legacy checkpoints require an explicit audited migration; test ledgers cannot open development trading data.");
            if ((checkpoint.FuturesCashPolicy ?? EmulatorFuturesCashPolicies.LegacyPrincipal) != scenario.FuturesCashPolicy
                || checkpoint.IntradayFuturesMarginPerContractUsd != scenario.IntradayFuturesMarginPerContractUsd)
                throw new InvalidDataException("Emulator checkpoint futures cash policy/margin differs; economic history cannot be reinterpreted.");
            if(checkpoint.CapitalPolicyVersion!=scenario.CapitalPolicyVersion)throw new InvalidDataException("Emulator capital policy differs; use an explicitly prepared separate ledger.");
            if ((checkpoint.ReplaySlippageTicks ?? 0) != scenario.ReplaySlippageTicks
                || (checkpoint.ReplayBrokerResponseLatencyTicks ?? 0) != (scenario.ReplayBrokerResponseLatency ?? TimeSpan.Zero).Ticks)
                throw new InvalidDataException("Emulator checkpoint execution cost/latency profile differs.");
            if (checkpoint.ResearchCostProfileVersion != scenario.ResearchCostProfileVersion || checkpoint.ResearchSessionDate != scenario.ResearchSessionDate ||
                checkpoint.ModeledExecutionCostPerContractSideUsd != scenario.ModeledExecutionCostPerContractSideUsd)
                throw new InvalidDataException("Retained research cost profile differs; original financial history cannot be repriced.");
            RestoreCheckpoint(checkpoint);
        }
        _committed = CreateCheckpoint();
        // Whole-run resumption is unsupported. A retained future operation may
        // only be reconstructed before its due instant under the same clock.
        if (pendingReplayOperations.Count != 0)
            throw new InvalidDataException("Retained pending replay dispatches require failed-run reconciliation; automatic run resumption is unsupported.");
    }

    public string AccountAlias => _scenario.AccountAlias;
    /// <summary>Rejects binding a replay quote owner to another ledger clock.
    /// This checks object ownership without changing the clock or ledger mode.</summary>
    public void VerifyBacktestingClock(IBacktestingEmulatorClock expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        if (!ReferenceEquals(_clock, expected)) throw new InvalidOperationException("EM.BACKTEST.CLOCK_OWNER_MISMATCH");
    }
    public long Generation { get { lock (_sync) { RequireCommitted(); return _generation; } } }
    public ImmutableArray<EmulatorJournalEntry> Journal { get { lock (_sync) { RequireCommitted(); return [.. _journal]; } } }
    public string LedgerHash
    {
        get
        {
            lock (_sync)
            {
                RequireCommitted();
                return Convert.ToHexString(SHA256.HashData(
                    JsonSerializer.SerializeToUtf8Bytes(CreateCheckpoint())));
            }
        }
    }

    public FrameworkDispatchReceipt Place(FrameworkOrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_sync)
        {
            var result = Transact(() =>
            {
                var hash = Fingerprint(request);
                if (executingReplayOperation != request.OperationId && _operations.TryGetValue(request.OperationId, out var prior))
                    return string.Equals(prior.Hash,hash,StringComparison.Ordinal) ? prior.Receipt : Receipt(request.OperationId, request.BrokerOrderId, FrameworkDispatchOutcome.RejectedLocally, "EM.OPERATION.CONFLICT", "Operation ID was reused with different content.");
                if (submissionOwnerEpoch > releasedSubmissionEpoch && acknowledgedSubmissionDepth == 0)
                    return Receipt(request.OperationId, request.BrokerOrderId, FrameworkDispatchOutcome.RejectedLocally,
                        "EM.SUBMISSION.EXCLUSIVE_OWNER", "The account is fenced to the acknowledged submission owner.");
                var failure = Validate(request);
                if (failure is not null)
                    return StoreAndPersist(request.OperationId, hash, Receipt(request.OperationId, request.BrokerOrderId, FrameworkDispatchOutcome.RejectedLocally, failure.Value.Code, failure.Value.Detail));
                if (_orders.TryGetValue(request.BrokerOrderId, out var existing))
                    return StoreAndPersist(request.OperationId, hash, Receipt(request.OperationId, request.BrokerOrderId, FrameworkDispatchOutcome.RejectedLocally, "EM.ORDER.EXISTS", $"Order already exists at revision {existing.Revision}."));
                if (DelayReplay(request.OperationId))
                {
                    if (ReplayTarget(request.BrokerOrderId) is not null)
                        return StoreAndPersist(request.OperationId, hash, Receipt(request.OperationId, request.BrokerOrderId, FrameworkDispatchOutcome.RejectedLocally, "EM.ORDER.EXISTS", "An order with this identity is already queued."));
                    return QueueReplay(hash, place: request);
                }
                _orders.Add(request.BrokerOrderId, new OrderState(request));
                Append("Place", request.BrokerOrderId, request.OperationId);
                var receipt = Faults.PlaceDispatchOutcomeUnknown
                    ? Store(request.OperationId, hash, Receipt(request.OperationId, request.BrokerOrderId,
                        FrameworkDispatchOutcome.OutcomeUnknown, "EM.DISPATCH.UNKNOWN",
                        "Synthetic order was accepted, but the local dispatch outcome is deliberately ambiguous."))
                    : Store(request.OperationId, hash, Receipt(request.OperationId, request.BrokerOrderId,
                        FrameworkDispatchOutcome.AcceptedForDispatch, "EM.DISPATCHED",
                        "Synthetic order accepted for matching; no fill implied."));
                if (Faults.SuppressAcknowledgement)
                    Persist();
                else
                    CommitAndPublish(new FrameworkBrokerObservation { Kind = FrameworkObservationKind.Acknowledged, ObservationId = ObservationId("ack", request.BrokerOrderId, _sequence), AccountAlias = AccountAlias, BrokerOrderId = request.BrokerOrderId, OperationId = request.OperationId, ComponentId = request.ComponentId, OrderRevision = 1, SourceEpoch = _generation, SourceSequence = _sequence, OccurredAtUtc = _clock.UtcNow });
                return receipt;
            });
            ScheduleOrderExpiry(request.BrokerOrderId);
            return result;
        }
    }

    public FrameworkDispatchReceipt Modify(FrameworkLimitUpdate request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_sync)
        {
            return Transact(() =>
            {
                var hash = Fingerprint(request);
                if (executingReplayOperation != request.OperationId && _operations.TryGetValue(request.OperationId, out var prior))
                    return string.Equals(prior.Hash,hash,StringComparison.Ordinal) ? prior.Receipt : Receipt(request.OperationId, request.BrokerOrderId, FrameworkDispatchOutcome.RejectedLocally, "EM.OPERATION.CONFLICT", "Operation ID was reused with different content.");
                var order = DelayReplay(request.OperationId) ? ReplayTarget(request.BrokerOrderId) : _orders.GetValueOrDefault(request.BrokerOrderId);
                if (!string.Equals(request.AccountAlias,AccountAlias,StringComparison.Ordinal) || order is null || order.Cancelled || order.Filled)
                    return StoreAndPersist(request.OperationId, hash, Receipt(request.OperationId, request.BrokerOrderId, FrameworkDispatchOutcome.RejectedLocally, "EM.ORDER.UNAVAILABLE", "Working order/account was not found."));
                if (request.ExpectedRevision != order.Revision || !ValidLimit(request.NewSignedNetDebitLimit, order.Request))
                    return StoreAndPersist(request.OperationId, hash, Receipt(request.OperationId, request.BrokerOrderId, FrameworkDispatchOutcome.RejectedLocally, "EM.LIMIT.INVALID", "Expected revision or approved price envelope is invalid."));
                if (DelayReplay(request.OperationId)) return QueueReplay(hash, modify: request);
                order.Revision++;
                order.Limit = request.NewSignedNetDebitLimit;
                // Later authoritative fills belong to the most recently accepted mutation. Keeping
                // this operation identity current lets the durable BrokerOrder stream correlate a
                // fill that follows a price change without weakening its operation guard.
                order.Request = order.Request with
                {
                    OperationId = request.OperationId,
                    SignedNetDebitLimit = request.NewSignedNetDebitLimit
                };
                Append("Modify", request.BrokerOrderId, request.OperationId);
                var receipt = Store(request.OperationId, hash, Receipt(request.OperationId, request.BrokerOrderId, FrameworkDispatchOutcome.AcceptedForDispatch, "EM.MODIFIED", "Price-only change accepted."));
                CommitAndPublish(new FrameworkBrokerObservation
                {
                    Kind = FrameworkObservationKind.Acknowledged,
                    ObservationId = ObservationId("modified", request.BrokerOrderId, _sequence),
                    AccountAlias = AccountAlias,
                    BrokerOrderId = request.BrokerOrderId,
                    OperationId = request.OperationId,
                    ComponentId = order.Request.ComponentId,
                    OrderRevision = order.Revision,
                    SourceEpoch = _generation,
                    SourceSequence = _sequence,
                    OccurredAtUtc = _clock.UtcNow
                });
                return receipt;
            });
        }
    }

    public FrameworkDispatchReceipt Cancel(FrameworkCancelRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_sync)
        {
            return Transact(() =>
            {
                var hash = Fingerprint(request);
                if (executingReplayOperation != request.OperationId && _operations.TryGetValue(request.OperationId, out var prior))
                    return string.Equals(prior.Hash,hash,StringComparison.Ordinal) ? prior.Receipt : Receipt(request.OperationId, request.BrokerOrderId, FrameworkDispatchOutcome.RejectedLocally, "EM.OPERATION.CONFLICT", "Operation ID was reused with different content.");
                var order = DelayReplay(request.OperationId) ? ReplayTarget(request.BrokerOrderId) : _orders.GetValueOrDefault(request.BrokerOrderId);
                if (!string.Equals(request.AccountAlias,AccountAlias,StringComparison.Ordinal) || order is null || request.ExpectedRevision != order.Revision)
                    return StoreAndPersist(request.OperationId, hash, Receipt(request.OperationId, request.BrokerOrderId, FrameworkDispatchOutcome.RejectedLocally, "EM.CANCEL.INVALID", "Order/account or revision is invalid."));
                if (DelayReplay(request.OperationId)) return QueueReplay(hash, cancel: request);
                if (!order.Filled && !order.Cancelled)
                {
                    order.Cancelled = true;
                    Append("Cancel", request.BrokerOrderId, request.OperationId);
                    CommitAndPublish(new FrameworkBrokerObservation { Kind = FrameworkObservationKind.Cancelled, ObservationId = ObservationId("cancel", request.BrokerOrderId, _sequence), AccountAlias = AccountAlias, BrokerOrderId = request.BrokerOrderId, OperationId = request.OperationId, ComponentId = order.Request.ComponentId, OrderRevision = order.Revision, SourceEpoch = _generation, SourceSequence = _sequence, OccurredAtUtc = _clock.UtcNow, ExecutionFinal = !Faults.AllowFillsAfterCancel });
                }
                return StoreAndPersist(request.OperationId, hash, Receipt(request.OperationId, request.BrokerOrderId, FrameworkDispatchOutcome.AcceptedForDispatch, "EM.CANCELLED", "Synthetic order cancelled or already final."));
            });
        }
    }

    /// <summary>Updates one transient top-of-book quote and evaluates only working orders that use its contract.</summary>
    public int PublishQuote(EmulatorQuote quote) => PublishQuoteCore(quote, retainUnmatchedReceipt: true);

    /// <summary>Replay has a single ordered source owner and cannot resume a
    /// failed worker. Retain its latest real book in memory; persist accepted
    /// matches and financial facts through the normal atomic transaction. Idle
    /// quotes do not grow the financial checkpoint or manufacture revisions.</summary>
    public int PublishBacktestingQuote(IBacktestingEmulatorClock owner, EmulatorQuote quote)
    {
        VerifyBacktestingClock(owner);
        return PublishQuoteCore(quote, retainUnmatchedReceipt: false);
    }

    int PublishQuoteCore(EmulatorQuote quote, bool retainUnmatchedReceipt)
    {
        ArgumentNullException.ThrowIfNull(quote);
        lock (_sync)
        {
            return Transact(() =>
            {
                if (string.IsNullOrWhiteSpace(quote.ContractId) || quote.MarketTimeUtc.Kind != DateTimeKind.Utc ||
                    quote.SourceEpoch <= 0 || quote.SourceSequence <= 0 || quote.Bid <= 0 || quote.Ask < quote.Bid ||
                    quote.BidSize < 0 || quote.AskSize < 0 || quote.MarketTimeUtc > _clock.UtcNow ||
                    _clock.UtcNow - quote.MarketTimeUtc > _scenario.MaximumQuoteAge ||
                    (_scenario.RequirePublishedMarketQuotes && !HasMarketProvenance(quote)))
                    return 0;
                var identity = QuoteIdentity(quote);
                if (_quoteReceipts.TryGetValue(identity, out var completed))
                {
                    if (completed.Quote != quote) throw new InvalidDataException("Emulator quote identity reused with another book.");
                    return 0;
                }
                if (_latestQuotes.TryGetValue(quote.ContractId, out var previous))
                {
                    if (!retainUnmatchedReceipt && QuoteIdentity(previous) == identity && previous != quote)
                        throw new InvalidDataException("Emulator replay quote identity reused with another book.");
                    if (quote.MarketTimeUtc < previous.MarketTimeUtc ||
                        quote.SourceEpoch == previous.SourceEpoch && quote.SourceSequence <= previous.SourceSequence) return 0;
                }
                _latestQuotes[quote.ContractId] = quote;
                var candidates = _orders.Values
                    .Where(order => (!order.Cancelled || Faults.AllowFillsAfterCancel) && !order.Filled &&
                        order.Request.Legs.Any(leg => string.Equals(leg.ContractId,quote.ContractId,StringComparison.Ordinal)))
                    .Select(order => order.Request.BrokerOrderId)
                    .ToArray();
                var matched = 0;
                foreach (var brokerOrderId in candidates)
                {
                    var order = _orders[brokerOrderId];
                    var quotes = new EmulatorQuote[order.Request.Legs.Length];
                    var complete = true;
                    for (var index = 0; index < order.Request.Legs.Length; index++)
                    {
                        if (!_latestQuotes.TryGetValue(order.Request.Legs[index].ContractId, out var found))
                        {
                            complete = false;
                            break;
                        }
                        quotes[index] = found;
                    }
                    if (complete && TryMatch(brokerOrderId, quotes)) matched++;
                }
                if (retainUnmatchedReceipt || matched != 0)
                {
                    _quoteReceipts.Add(identity, new(quote, matched));
                    Persist();
                }
                return matched;
            });
        }
    }

    /// <summary>Records an explicitly unavailable book without a fill. The zero
    /// marker replaces the executable cache and retains ordering/deduplication
    /// evidence, so a delayed prior quote cannot revive the withdrawn book.</summary>
    public bool WithdrawQuote(string contractId, DateTime marketTimeUtc, long sourceEpoch, long sourceSequence, string? marketDataSource)
        => WithdrawQuoteCore(contractId, marketTimeUtc, sourceEpoch, sourceSequence, marketDataSource, true);

    public bool WithdrawBacktestingQuote(IBacktestingEmulatorClock owner, string contractId, DateTime marketTimeUtc,
        long sourceEpoch, long sourceSequence, string? marketDataSource)
    {
        VerifyBacktestingClock(owner);
        return WithdrawQuoteCore(contractId, marketTimeUtc, sourceEpoch, sourceSequence, marketDataSource, false);
    }

    bool WithdrawQuoteCore(string contractId, DateTime marketTimeUtc, long sourceEpoch, long sourceSequence,
        string? marketDataSource, bool retainRepeatedWithdrawal)
    {
        var marker = new EmulatorQuote(contractId, 0, 0, 0, 0, marketTimeUtc, sourceEpoch, sourceSequence, marketDataSource);
        lock (_sync)
        {
            return Transact(() =>
            {
                if (string.IsNullOrWhiteSpace(contractId) || marketTimeUtc.Kind != DateTimeKind.Utc ||
                    sourceEpoch <= 0 || sourceSequence <= 0 || marketTimeUtc > _clock.UtcNow ||
                    _clock.UtcNow - marketTimeUtc > _scenario.MaximumQuoteAge ||
                    (_scenario.RequirePublishedMarketQuotes && !HasMarketProvenance(marker))) return false;
                var identity = QuoteIdentity(marker);
                if (_quoteReceipts.TryGetValue(identity, out var prior))
                {
                    if (prior.Quote != marker) throw new InvalidDataException("Emulator quote identity reused for a withdrawal.");
                    return false;
                }
                if (_latestQuotes.TryGetValue(contractId, out var previous) &&
                    (marketTimeUtc < previous.MarketTimeUtc || sourceEpoch == previous.SourceEpoch && sourceSequence <= previous.SourceSequence)) return false;
                _latestQuotes[contractId] = marker;
                // The first unavailable marker must survive recovery. Once the
                // durable book is already unavailable, advancing its source
                // high-water mark does not require another checkpoint.
                if (retainRepeatedWithdrawal || previous is null || previous.Bid != 0 || previous.Ask != 0)
                {
                    _quoteReceipts.Add(identity, new(marker, 0));
                    Persist();
                }
                return true;
            });
        }
    }

    /// <summary>Match a complete quote set once; a missing, stale or mixed-source quote keeps the order working.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "All validation and accepted fill facts are evaluated under one ledger lock to preserve deterministic atomic matching.")]
    public bool TryMatch(string brokerOrderId, IReadOnlyList<EmulatorQuote> quotes)
    {
        ArgumentNullException.ThrowIfNull(quotes);
        lock (_sync)
        {
            return Transact(() =>
            {
                if (_quarantines.Values.Any(q => q.BrokerOrderIds.Contains(brokerOrderId, StringComparer.Ordinal)) || Faults.DisconnectMarketMatching ||
                    !_orders.TryGetValue(brokerOrderId, out var order) ||
                    order.Cancelled && !Faults.AllowFillsAfterCancel || order.Filled) return false;
                if (_clock.UtcNow >= order.Request.ValidUntilUtc)
                {
                    ExpireOrder(order);
                    return false;
                }
                var matchKey = MatchIdentity(brokerOrderId, order.Revision, quotes);
                if (_matchReceipts.TryGetValue(matchKey, out var completedMatch))
                {
                    // Offline simulation can cap executable size without changing the source quote identity.
                    // An accepted quote set cannot execute twice; raw publication receipts still validate the full book.
                    if (!completedMatch.Quotes.Zip(quotes).All(pair => pair.First.Bid == pair.Second.Bid && pair.First.Ask == pair.Second.Ask))
                        throw new InvalidDataException("Emulator match identity reused with another price.");
                    return false;
                }
                var legs = order.Request.Legs;
                if (quotes.Count != legs.Length || quotes.Count == 0) return false;
                var epoch = quotes[0].SourceEpoch;
                var earliestMarketTime = quotes.Min(quote => quote.MarketTimeUtc);
                var latestMarketTime = quotes.Max(quote => quote.MarketTimeUtc);
                if (latestMarketTime - earliestMarketTime > _scenario.MaximumQuoteAge) return false;
                decimal netDebit = 0;
                var availableStrategyUnits = int.MaxValue;
                for (var i = 0; i < legs.Length; i++)
                {
                    var leg = legs[i];
                    var quote = quotes[i];
                    if (_scenario.RequirePublishedMarketQuotes &&
                        (!_latestQuotes.TryGetValue(quote.ContractId, out var published) ||
                         !HasMarketProvenance(published) ||
                         published != (quote with { BidSize = published.BidSize, AskSize = published.AskSize }) ||
                         quote.BidSize > published.BidSize || quote.AskSize > published.AskSize)) return false;
                    if (!string.Equals(leg.ContractId,quote.ContractId,StringComparison.Ordinal) || quote.SourceEpoch <= 0 || quote.SourceSequence <= 0 || quote.SourceEpoch != epoch ||
                        quote.MarketTimeUtc.Kind != DateTimeKind.Utc || quote.MarketTimeUtc > _clock.UtcNow ||
                        _clock.UtcNow - quote.MarketTimeUtc > _scenario.MaximumQuoteAge || quote.Bid <= 0 ||
                        quote.Ask < quote.Bid) return false;
                    var executableSize = leg.SignedQuantity > 0 ? quote.AskSize : quote.BidSize;
                    if (_scenario.RequirePublishedMarketQuotes)
                        executableSize -= ConsumedLiquidity(quote, leg.SignedQuantity > 0);
                    if (executableSize <= 0) return false;
                    availableStrategyUnits = Math.Min(availableStrategyUnits, executableSize);
                    var executablePrice = ReplayFillPrice(leg, quote, order.Request.TickIncrement);
                    if (executablePrice <= 0 || ReplayExecutionConfigured && (quote.Bid % order.Request.TickIncrement != 0 || quote.Ask % order.Request.TickIncrement != 0)) return false;
                    netDebit += executablePrice * leg.SignedQuantity;
                }
                // Combo limits are quoted per balanced strategy unit, not per total order quantity.
                var totalUnits = Math.Abs(legs[0].SignedQuantity);
                var remainingUnits = totalUnits - order.FilledStrategyUnits;
                if(_scenario.CapitalPolicyVersion==EmulatorScenario.StoneXPolicyVersion && availableStrategyUnits<remainingUnits)return false;
                var fillUnits = Math.Min(remainingUnits,
                    Math.Min(availableStrategyUnits, _scenario.MaximumStrategyUnitsPerFill));
                if (fillUnits <= 0) return false;
                var netDebitPerUnit = netDebit / totalUnits;
                if (order.Request.OrderType == FrameworkOrderType.Limit && netDebitPerUnit > order.Limit) return false;
                var fee = _scenario.PerLegCommission * legs.Length * fillUnits;
                var modeledCost = _scenario.ModeledExecutionCostPerContractSideUsd * legs.Length * fillUnits;
                var variationMargin = UsesFuturesVariation(order.Request);
                var cashMovement = netDebitPerUnit * fillUnits * legs[0].CashMultiplier;
                if (variationMargin)
                {
                    var leg = legs[0]; var previous = _positions.GetValueOrDefault(leg.ContractId);
                    if (order.Request.IsClosing)
                    {
                        if (previous is null || Math.Sign(previous.SignedQuantity) == Math.Sign(leg.SignedQuantity)
                            || fillUnits > Math.Abs(previous.SignedQuantity)) return false;
                        var fillPrice = ReplayFillPrice(leg, quotes[0], order.Request.TickIncrement);
                        cashMovement = -(fillPrice - previous.AveragePrice) * fillUnits * Math.Sign(previous.SignedQuantity) * leg.CashMultiplier;
                    }
                    else
                    {
                        if (_positions.Values.Any(position => position.SignedQuantity != 0)) return false;
                        cashMovement = 0; // Futures principal is not exchanged.
                    }
                }
                order.FilledStrategyUnits += fillUnits;
                order.Filled = order.FilledStrategyUnits == totalUnits;
                _cash -= cashMovement + fee + modeledCost;
                var executionFacts = new List<FrameworkBrokerObservation>(legs.Length);
                var commissionFacts = new List<FrameworkBrokerObservation>(legs.Length);
                var pendingFacts = new List<FrameworkBrokerObservation>(legs.Length * 2 + 2);
                foreach (var leg in legs)
                {
                    var quote = quotes[Array.FindIndex(legs, x => x.LegId == leg.LegId)];
                    var price = ReplayFillPrice(leg, quote, order.Request.TickIncrement);
                    var previous = _positions.GetValueOrDefault(leg.ContractId);
                    var filledQuantity = Math.Sign(leg.SignedQuantity) * fillUnits;
                    var quantity = (previous?.SignedQuantity ?? 0) + filledQuantity;
                    if (quantity == 0) _positions.Remove(leg.ContractId);
                    else _positions[leg.ContractId] = new FrameworkAccountPosition(leg.ContractId, quantity,
                        variationMargin && previous is not null
                            ? order.Request.IsClosing ? previous.AveragePrice
                                : (Math.Abs(previous.SignedQuantity) * previous.AveragePrice + fillUnits * price) / Math.Abs(quantity)
                            : price);
                    Append("Execution", brokerOrderId, order.Request.OperationId);
                    var execId = $"EM-{brokerOrderId}-{leg.LegId:N}-{_sequence}";
                    executionFacts.Add(new FrameworkBrokerObservation { Kind = FrameworkObservationKind.Execution, ObservationId = ObservationId("exec", brokerOrderId, _sequence), AccountAlias = AccountAlias, BrokerOrderId = brokerOrderId, OperationId = order.Request.OperationId, ComponentId = order.Request.ComponentId, LegId = leg.LegId, ContractId = leg.ContractId, ExternalExecutionId = execId, SignedQuantity = filledQuantity, Price = price, OrderRevision = order.Revision, SourceEpoch = epoch, SourceSequence = quote.SourceSequence, OccurredAtUtc = _clock.UtcNow });
                    Append("Commission", brokerOrderId, order.Request.OperationId);
                    commissionFacts.Add(new FrameworkBrokerObservation { Kind = FrameworkObservationKind.Commission, ObservationId = ObservationId("fee", brokerOrderId, _sequence), AccountAlias = AccountAlias, BrokerOrderId = brokerOrderId, OperationId = order.Request.OperationId, ComponentId = order.Request.ComponentId, LegId = leg.LegId, ContractId = leg.ContractId, ExternalExecutionId = execId, Commission = _scenario.PerLegCommission * fillUnits, ModeledExecutionCostUsd = _scenario.ModeledExecutionCostPerContractSideUsd * fillUnits, ModeledExecutionCostProfile = _scenario.ResearchCostProfileVersion, OrderRevision = order.Revision, SourceEpoch = epoch, SourceSequence = quote.SourceSequence, OccurredAtUtc = _clock.UtcNow });
                }
                if (Faults.PublishCommissionBeforeExecution)
                {
                    pendingFacts.AddRange(commissionFacts);
                    pendingFacts.AddRange(executionFacts);
                }
                else
                {
                    pendingFacts.AddRange(executionFacts);
                    pendingFacts.AddRange(commissionFacts);
                }
                if (order.Filled)
                {
                    Append("OrderCompleted", brokerOrderId, order.Request.OperationId);
                    pendingFacts.Add(new FrameworkBrokerObservation
                    {
                        Kind = FrameworkObservationKind.OrderCompleted,
                        ObservationId = ObservationId("completed", brokerOrderId, _sequence),
                        AccountAlias = AccountAlias,
                        BrokerOrderId = brokerOrderId,
                        OperationId = order.Request.OperationId,
                        ComponentId = order.Request.ComponentId,
                        OrderRevision = order.Revision,
                        SourceEpoch = epoch,
                        SourceSequence = _sequence,
                        OccurredAtUtc = _clock.UtcNow
                    });
                }
                _generation++;
                Append("Account", brokerOrderId, order.Request.OperationId);
                pendingFacts.Add(new FrameworkBrokerObservation { Kind = FrameworkObservationKind.AccountSnapshot, ObservationId = ObservationId("account", brokerOrderId, _sequence), AccountAlias = AccountAlias, BrokerOrderId = brokerOrderId, OperationId = order.Request.OperationId, SourceEpoch = _generation, SourceSequence = _sequence, OccurredAtUtc = _clock.UtcNow });
                _matchReceipts.Add(matchKey, new(matchKey, brokerOrderId, order.Revision, quotes.ToArray(), fillUnits));
                CommitAndPublish([.. pendingFacts]);
                return true;
            });
        }
    }

    public bool HasFreshMarketQuotes(string brokerOrderId)
    {
        lock (_sync) { RequireCommitted(); return _orders.TryGetValue(brokerOrderId, out var order) &&
            order.Request.Legs.All(leg => _latestQuotes.TryGetValue(leg.ContractId, out var quote) &&
                quote.MarketTimeUtc.Kind == DateTimeKind.Utc && quote.MarketTimeUtc <= _clock.UtcNow
                && _clock.UtcNow - quote.MarketTimeUtc <= _scenario.MaximumQuoteAge
                && quote.Bid > 0 && quote.Ask >= quote.Bid
                && (leg.SignedQuantity > 0 ? quote.AskSize : quote.BidSize) > 0); }
    }

    public int RemainingStrategyUnits(string brokerOrderId)
    {
        lock (_sync) { RequireCommitted(); return _orders.TryGetValue(brokerOrderId, out var order) && !order.Cancelled && !order.Filled
            ? Math.Abs(order.Request.Legs[0].SignedQuantity) - order.FilledStrategyUnits : 0; }
    }

    /// <summary>Attempts a quote-backed fill without fabricating prices, liquidity or quote timestamps.</summary>
    public bool SimulateOfflineFill(string brokerOrderId, int strategyUnits)
    {
        // A replay fill belongs to an admitted source frame, never a physical
        // polling loop reusing a cached quote between frames.
        if (_clock is IBacktestingEmulatorClock) return false;
        lock (_sync)
        {
            return Transact(() =>
            {
                if (strategyUnits <= 0 || !_orders.TryGetValue(brokerOrderId, out var order) || order.Cancelled || order.Filled)
                    return false;
                var legs = order.Request.Legs;
                var quotes = new EmulatorQuote[legs.Length];
                for (var i=0;i<legs.Length;i++) {
                    if (!_latestQuotes.TryGetValue(legs[i].ContractId,out var quote)) return false;
                    quotes[i]=quote with { BidSize=Math.Min(quote.BidSize,strategyUnits), AskSize=Math.Min(quote.AskSize,strategyUnits) };
                }
                // TryMatch enforces freshness, coherent epochs, executable depth and the approved limit.
                return TryMatch(brokerOrderId, quotes);
            });
        }
    }

    /// <summary>Commits an actual owner checkpoint for a logical account refresh.
    /// This gives account authority a new durable observation revision without
    /// inventing an execution, cash movement or journal entry. Bind only to a
    /// replay timer admitted by the causal coordinator, never physical polling.</summary>
    public (long Generation, long SourceSequence) CommitBacktestingAccountRefresh(IBacktestingEmulatorClock owner)
    {
        VerifyBacktestingClock(owner);
        lock (_sync)
        {
            Transact(() => { ExpireWorkingOrders(); Persist(); return 0; });
            foreach (var brokerOrderId in _orders.Keys) ScheduleOrderExpiry(brokerOrderId);
            return (_generation, _commitRevision);
        }
    }

    public FrameworkAccountSnapshot Snapshot()
    {
        lock (_sync)
        {
            var available = _cash - ActiveReserve();
            return new FrameworkAccountSnapshot
            {
                AccountAlias = AccountAlias,
                Currency = _scenario.Currency,
                CashBalance = _cash,
                AvailableFunds = available,
                Complete = _pendingCommit is null,
                NewRiskAllowed = _pendingCommit is null && available >= 0,
                Generation = _generation,
                SourceSequence = _commitRevision,
                AsOfUtc = _clock.UtcNow,
                Positions = [.. _positions.Values]
            };
        }
    }

    public FrameworkBrokerObservation[] Reconcile(string brokerOrderId)
    {
        lock (_sync) { RequireCommitted(); return [.. _observations.Where(x => string.Equals(x.BrokerOrderId,brokerOrderId,StringComparison.Ordinal))]; }
    }

    /// <summary>Applies an audited price-only correction once, retaining the original broker observations.</summary>
    public FrameworkDispatchReceipt CorrectVerifiedClosingPrices(Guid correctionId, string brokerOrderId,
        IReadOnlyDictionary<string, decimal> verifiedPrices, string evidenceSha256)
    {
        ArgumentNullException.ThrowIfNull(verifiedPrices);
        if (correctionId == Guid.Empty || evidenceSha256.Length != 64 || verifiedPrices.Count != 4
            || verifiedPrices.Values.Any(price => price <= 0))
            throw new ArgumentException("Identified four-leg price correction with a source hash is required.");
        lock (_sync)
        {
            return Transact(() =>
            {
                var hash = Fingerprint(new { brokerOrderId, evidenceSha256,
                    Prices = verifiedPrices.OrderBy(x => x.Key, StringComparer.Ordinal).ToArray() });
                if (_operations.TryGetValue(correctionId, out var prior))
                    return prior.Hash == hash ? prior.Receipt : throw new InvalidOperationException("Correction identity conflicts with prior evidence.");
                if (!_orders.TryGetValue(brokerOrderId, out var order) || !order.Filled
                    || order.Request.Shape != FrameworkOrderShape.IronCondor)
                    throw new InvalidOperationException("A completed four-leg order is required.");
                var originals = _observations.Where(x => x.BrokerOrderId == brokerOrderId
                    && x.Kind == FrameworkObservationKind.Execution).ToArray();
                if (originals.Length != 4 || originals.Any(x => x.Price != 1m)
                    || originals.Select(x => x.ContractId).Distinct(StringComparer.Ordinal).Count() != 4)
                    throw new InvalidOperationException("Correction requires the complete original synthetic one-point fill set.");
                decimal cashDelta = 0;
                foreach (var leg in order.Request.Legs)
                {
                    var fill = originals.Single(x => x.LegId == leg.LegId && x.ContractId == leg.ContractId);
                    if (fill.SignedQuantity != leg.SignedQuantity || !verifiedPrices.TryGetValue(leg.ContractId, out var price)
                        || _positions.TryGetValue(leg.ContractId, out var position) && position.SignedQuantity != 0)
                        throw new InvalidOperationException("Correction must preserve fully closed quantities.");
                    cashDelta -= (price - fill.Price) * fill.SignedQuantity * leg.CashMultiplier;
                }
                _cash += cashDelta;
                _generation++;
                Append("VerifiedClosingPriceCorrection", brokerOrderId, correctionId);
                return StoreAndPersist(correctionId, hash, Receipt(correctionId, brokerOrderId,
                    FrameworkDispatchOutcome.AcceptedForDispatch, "EM.PRICE_CORRECTED", evidenceSha256));
            });
        }
    }

    public IAsyncEnumerable<FrameworkBrokerObservation> ObserveAccount(CancellationToken token) => ObserveLatestAccount(token);

    private (string Code, string Detail)? Validate(FrameworkOrderRequest r)
    {
        if (r.TimeInForce is not ("Day" or "GTC") || r.AlgorithmPace is not ("Patient" or "Normal" or "Urgent")) return ("EM.EXECUTION.INVALID", "Unsupported time in force or pace.");
        if (!string.Equals(r.AccountAlias,AccountAlias,StringComparison.Ordinal) || string.IsNullOrWhiteSpace(r.BrokerOrderId) || r.OperationId == Guid.Empty || r.ComponentId == Guid.Empty || string.IsNullOrWhiteSpace(r.ApprovalHash)) return ("EM.IDENTITY.INVALID", "Account/order/operation/approval is missing or mismatched.");
        if (r.OrderType is not (FrameworkOrderType.Market or FrameworkOrderType.Limit)
            || r.Algorithm is not (FrameworkOrderAlgorithm.None or FrameworkOrderAlgorithm.Adaptive))
            return ("EM.CAPABILITY.UNSUPPORTED", "Only None/Adaptive on Market/Limit orders are emulated.");
        if (r.ValidUntilUtc.Kind != DateTimeKind.Utc || r.ValidUntilUtc <= _clock.UtcNow) return ("EM.EXPIRED", "Approved order is expired or time is not UTC.");
        if(_scenario.CapitalPolicyVersion==EmulatorScenario.StoneXPolicyVersion && !r.IsClosing &&
            (_positions.Values.Any(x=>x.SignedQuantity!=0)||_orders.Values.Any(x=>!x.Request.IsClosing&&!x.Cancelled&&!x.Filled)||pendingReplayOperations.Values.Any(x=>x.Place is{IsClosing:false} pending&&pending.OperationId!=r.OperationId)))
            return ("EM.STONEX.POSITION_PENDING_OR_OPEN","Only one pending or open ES position is allowed; no add-back.");
        var expected = r.Shape switch { FrameworkOrderShape.FuturesOutright => 1, FrameworkOrderShape.VerticalSpread => 2, FrameworkOrderShape.IronCondor => 4, _ => 0 };
        if (expected == 0 || r.Legs.Length != expected || r.Legs.Any(x => x.LegId == Guid.Empty || string.IsNullOrWhiteSpace(x.ContractId) || x.SignedQuantity == 0 || x.CashMultiplier <= 0) || r.Legs.Select(x => x.LegId).Distinct().Count() != expected) return ("EM.SHAPE.UNSUPPORTED", "Approved component does not have the expected distinct contract legs and cash multipliers.");
        if(_scenario.CapitalPolicyVersion==EmulatorScenario.StoneXPolicyVersion && r.IsClosing &&
           (!_positions.TryGetValue(r.Legs[0].ContractId,out var currentPosition) || Math.Sign(currentPosition.SignedQuantity)==Math.Sign(r.Legs[0].SignedQuantity) ||
            Math.Abs((long)r.Legs[0].SignedQuantity)>Math.Abs((long)currentPosition.SignedQuantity) ||
            _orders.Values.Any(x=>x.Request.IsClosing&&!x.Filled&&!x.Cancelled)||pendingReplayOperations.Values.Any(x=>x.Place is{IsClosing:true} pending&&pending.OperationId!=r.OperationId)))
            return ("EM.STONEX.MATCHED_REDUCTION_REQUIRED","Close must reduce the current position and cannot overlap another pending close.");
        if (r.Shape == FrameworkOrderShape.FuturesOutright && r.Legs[0].Strike is not null) return ("EM.SHAPE.INVALID", "Futures outright cannot contain option strike.");
        if (ReplayExecutionConfigured && (r.Shape != FrameworkOrderShape.FuturesOutright || r.Legs.Length != 1
            || !r.Legs[0].ContractId.StartsWith("ES", StringComparison.Ordinal) || r.Legs[0].CashMultiplier != 50
            || (Math.Abs((long)r.Legs[0].SignedQuantity) < 1 || Math.Abs((long)r.Legs[0].SignedQuantity) > (_scenario.CapitalPolicyVersion==EmulatorScenario.StoneXPolicyVersion?15:1)) || r.TickIncrement != .25m || _scenario.Currency != "USD"))
            return ("EM.REPLAY.EXECUTION_SCOPE", "Version-one replay costs/latency require one USD ES outright contract, multiplier50 and tick0.25.");
        if (UsesFuturesVariation(r) && (!r.Legs[0].ContractId.StartsWith("ES", StringComparison.Ordinal)
            || (Math.Abs((long)r.Legs[0].SignedQuantity) < 1 || Math.Abs((long)r.Legs[0].SignedQuantity) > (_scenario.CapitalPolicyVersion==EmulatorScenario.StoneXPolicyVersion?15:1)) || r.Legs[0].CashMultiplier != 50 || r.TickIncrement != .25m || _scenario.Currency != "USD"))
            return ("EM.FUTURES_CASH_SCOPE", "Intraday variation-margin cash is qualified only for one USD ES outright contract with multiplier50 and tick0.25.");
        if (r.Shape != FrameworkOrderShape.FuturesOutright && r.Legs.Any(x => Math.Abs(x.SignedQuantity) != Math.Abs(r.Legs[0].SignedQuantity))) return ("EM.SHAPE.UNBALANCED", "Combo legs must have one balanced strategy unit ratio.");
        if (r.Legs.Any(x => x.CashMultiplier != r.Legs[0].CashMultiplier)) return ("EM.MULTIPLIER.MISMATCH", "Combo leg cash multipliers must be coherent.");
        if (r.OrderType == FrameworkOrderType.Limit && !ValidLimit(r.SignedNetDebitLimit, r)) return ("EM.LIMIT.INVALID", "Signed net debit limit is outside approved tick-aligned bounds.");
        if (r.OrderType == FrameworkOrderType.Market && r.TickIncrement <= 0)
            return ("EM.MARKET.INVALID", "Market orders still require a positive contract tick for execution evidence.");
        return null;
    }

    private decimal ActiveReserve(string? except = null) => _orders.Values
        .Where(x => !x.Filled && !x.Cancelled && !string.Equals(x.Request.BrokerOrderId,except,StringComparison.Ordinal))
        .Sum(ReserveFor) + FuturesPositionReserve() + pendingReplayOperations.Values
            .Where(value => value.Place is { } request && request.BrokerOrderId != except)
            .Sum(value => ReserveFor(value.Place!));

    bool UsesFuturesVariation(FrameworkOrderRequest request) => _scenario.FuturesCashPolicy == EmulatorFuturesCashPolicies.IntradayEsVariationMargin
        && request.Shape == FrameworkOrderShape.FuturesOutright;

    decimal FuturesPositionReserve() => _scenario.FuturesCashPolicy != EmulatorFuturesCashPolicies.IntradayEsVariationMargin ? 0
        : _positions.Values.Where(position => _orders.Values.Any(order => UsesFuturesVariation(order.Request)
            && order.Request.Legs[0].ContractId == position.ContractId)).Sum(position => Math.Abs(position.SignedQuantity) * _scenario.IntradayFuturesMarginPerContractUsd!.Value);

    private decimal ReserveFor(OrderState order)
    {
        var totalUnits = Math.Abs(order.Request.Legs[0].SignedQuantity);
        var remainingUnits = totalUnits - order.FilledStrategyUnits;
        return totalUnits == 0 ? 0 : ReserveFor(order.Request) * remainingUnits / totalUnits;
    }

    private decimal ReserveFor(FrameworkOrderRequest request)
    {
        var units = Math.Abs(request.Legs[0].SignedQuantity);
        if (UsesFuturesVariation(request))
        {
            var fees = (_scenario.PerLegCommission + _scenario.ModeledExecutionCostPerContractSideUsd) * units;
            // Approved stress/loss charges remain Portfolio risk constraints;
            // they are not an additional broker cash principal exchange.
            return request.IsClosing ? fees : _scenario.IntradayFuturesMarginPerContractUsd!.Value * units + fees;
        }
        var positiveDebit = Math.Max(0, request.MaximumLimit * units * request.Legs[0].CashMultiplier);
        var fee = (_scenario.PerLegCommission + _scenario.ModeledExecutionCostPerContractSideUsd) * request.Legs.Sum(x => Math.Abs(x.SignedQuantity));
        return Math.Max(Math.Max(request.RequiredCapital, request.MaximumLoss), positiveDebit + fee);
    }

    private static bool ValidLimit(decimal limit, FrameworkOrderRequest r) => r.TickIncrement > 0 && r.MinimumLimit <= r.MaximumLimit && limit >= r.MinimumLimit && limit <= r.MaximumLimit && decimal.Remainder(limit, r.TickIncrement) == 0;
    private static string Fingerprint<T>(T value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(value))));
    private FrameworkDispatchReceipt Receipt(Guid op, string id, FrameworkDispatchOutcome outcome, string category, string detail) => new(outcome, op, id, category, detail, _clock.UtcNow);
    private FrameworkDispatchReceipt Store(Guid op, string hash, FrameworkDispatchReceipt receipt)
    {
        if (op != Guid.Empty)
        {
            if (executingReplayOperation != op) _operations.Add(op, (hash, receipt));
            else if (!_operations.TryGetValue(op, out var original) || original.Hash != hash)
                throw new InvalidOperationException("EM.REPLAY.DISPATCH_RECEIPT_MISMATCH");
        }
        return receipt;
    }
    private FrameworkDispatchReceipt StoreAndPersist(Guid op, string hash, FrameworkDispatchReceipt receipt)
    {
        Store(op, hash, receipt);
        Persist();
        return receipt;
    }
    private void Append(string kind, string id, Guid op) { _sequence++; _journal.Add(new EmulatorJournalEntry(_sequence, kind, id, op, _cash, _clock.UtcNow)); }
    private void CommitAndPublish(params FrameworkBrokerObservation[] facts)
    {
        _observations.AddRange(facts);
        foreach (var fact in facts) _observationIndexes.Add(fact.ObservationId, _observationIndexes.Count);
        Persist();
        _pendingFacts.AddRange(facts);
    }

    private void PublishFacts(IEnumerable<FrameworkBrokerObservation> facts)
    {
        foreach (var fact in facts)
        {
            if (fact.Kind == FrameworkObservationKind.AccountSnapshot)
                _accountEvents.Writer.TryWrite(true);
            else _orderEvents.Writer.TryWrite(true);
        }
    }

    private void Persist() => _dirty = true;

    private EmulatorLedgerCheckpoint CreateCheckpoint() => new(_cash, _sequence, _generation,
        [.. _orders.Values.Select(x => new EmulatorOrderCheckpoint(
            x.Request, x.Limit, x.Revision, x.Filled, x.Cancelled, x.FilledStrategyUnits))],
        [.. _operations.Select(x => new EmulatorOperationCheckpoint(x.Key, x.Value.Hash, x.Value.Receipt))],
        [.. _positions.Values], [.. _journal], [.. _observations], _commitRevision, [.. _latestQuotes.Values], [.. _quoteReceipts.Values], [.. _matchReceipts.Values], _publishedOrderObservationCount, _ownerCheckpoints.Count==0?null:[.. _ownerCheckpoints.Values], _scenario.IsolationScope, AccountAlias, _quarantines.Count == 0 ? null : [.. _quarantines.Values.Select(CopyQuarantine)], _historicalCash.Count == 0 ? null : [.. _historicalCash.Values.Select(CopyHistoricalCash)], _positionRecoveries.Count==0?null:[.._positionRecoveries.Values.Select(CopyPositionRecovery)],
        _scenario.FuturesCashPolicy == EmulatorFuturesCashPolicies.LegacyPrincipal ? null : _scenario.FuturesCashPolicy, _scenario.IntradayFuturesMarginPerContractUsd,
        _scenario.ReplaySlippageTicks == 0 ? null : _scenario.ReplaySlippageTicks,
        ReplayLatency == TimeSpan.Zero ? null : ReplayLatency.Ticks,
        pendingReplayOperations.Count == 0 ? null : [.. pendingReplayOperations.Values],
        submissionOwnerEpoch, submissionIdentities.Count == 0 ? null : [.. submissionIdentities.Values],
        submissionRecoveryFences.Count == 0 ? null : [.. submissionRecoveryFences.Values], releasedSubmissionEpoch, expirySettlement){CapitalPolicyVersion=_scenario.CapitalPolicyVersion,
            ResearchCostProfileVersion=_scenario.ResearchCostProfileVersion,ResearchSessionDate=_scenario.ResearchSessionDate,
            ModeledExecutionCostPerContractSideUsd=_scenario.ModeledExecutionCostPerContractSideUsd};
    private static Guid ObservationId(string kind, string id, long seq) => new(SHA256.HashData(Encoding.UTF8.GetBytes($"{kind}|{id}|{seq}"))[..16]);

    private sealed class OrderState(FrameworkOrderRequest request)
    {
        public FrameworkOrderRequest Request { get; set; } = request;
        public decimal Limit { get; set; } = request.SignedNetDebitLimit;
        public int Revision { get; set; } = 1;
        public bool Filled { get; set; }
        public bool Cancelled { get; set; }
        public int FilledStrategyUnits { get; set; }
    }
}

