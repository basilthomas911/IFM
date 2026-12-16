using MessagePack;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.ResultViews;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;
using TomasAI.IFM.Framework.TradeBroker.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Worker.ResultViews;

public sealed record ReplayResultsReadScope(Guid RunId, long Generation, string RequestSha256,
    string TargetRegistrySha256, string SourceManifestSha256, string StrategyPresetSha256,
    int PortfolioId, int FundId, int BookId, int CashAccountId, int RealizedAccountId, int CommissionAccountId,
    Guid OpeningOperationId, decimal InitialCapitalUsd, decimal CommissionPerSideUsd, string BrokerAccount, BacktestingResultSession[] Sessions);

public interface IReplayResultsReader
{
    Task<BacktestingResultsData> CaptureAsync(bool terminal, CancellationToken token, ReplayFinancialReconciliationReport? final = null);
}

/// <summary>Presentation-only independent owning reads. This never runs reconciliation,
/// requests actors, refreshes accounts or updates any trading or financial projection.</summary>
public sealed class ReplayResultsReader(IFinancialQueryStore financial, IPortfolioDbReadContext portfolio,
    ITradeDbReadContext trades, IEventSourceActorDbContext events, ReplayResultsReadScope expected,
    Func<FrameworkAccountSnapshot> brokerSnapshot, Func<DateTimeOffset> logicalClock, IReplaySingleActorTradeSource? singleActor = null) : IReplayResultsReader
{
    long cachedRevision = -1;
    DateTimeOffset cachedTradeObservedAt;
    ResultTradeFact[] cachedTrades = [];
    ResultJournalFact[] cachedJournals = [];
    readonly FinancialReadScope scope = new() { PortfolioId = expected.PortfolioId, FundId = expected.FundId,
        Access = new("Backtesting read-only Results observer", ["PortfolioAdministrator"]) };

    public async Task<BacktestingResultsData> CaptureAsync(bool terminal, CancellationToken token,
        ReplayFinancialReconciliationReport? final = null)
    {
        var started = logicalClock();
        if (started < expected.Sessions.Min(session => session.StartUtc))
            throw new InvalidDataException("BACKTEST.RESULTS.AWAITING_BUSINESS_ADMISSION");
        var first = expected.Sessions.Min(session => session.ValueDate);
        var throughDate = TomasAI.IFM.Domain.MarketData.Shared.FuturesTradingValueDate.GetOperational(started);
        var request = new GetFundPerformanceMetricsRequest(first, throughDate);
        var before = await financial.ReadObserverSnapshotAsync(scope, request, token).ConfigureAwait(false);
        if (before.Status != FinancialReadStatus.Found || before.Value is not { Balances.MigrationQualified: true }
            || before.Value.Balances.BookId != expected.BookId || before.Value.Metrics.Currency != "USD")
            throw new InvalidDataException("BACKTEST.RESULTS.FINANCIAL_SNAPSHOT_UNAVAILABLE");
        var reload = before.FinancialRevision != cachedRevision;
        var journals = reload ? await Journals(before.FinancialRevision, started, token).ConfigureAwait(false) : cachedJournals;
        var tradeFacts = reload ? await Trades(started, token).ConfigureAwait(false) : cachedTrades;
        var after = await financial.ReadObserverSnapshotAsync(scope, request, token).ConfigureAwait(false);
        var broker = brokerSnapshot();
        var ended = logicalClock();
        if (before.FinancialRevision != after.FinancialRevision || after.Status != FinancialReadStatus.Found
            || after.Value is null || ended < started
            || TomasAI.IFM.Domain.MarketData.Shared.FuturesTradingValueDate.GetOperational(ended) != throughDate)
            throw new InvalidDataException("BACKTEST.RESULTS.OBSERVATION_ADVANCED");
        var cashRows = after.Value.Balances.Accounts.Where(account => account.AccountId == expected.CashAccountId
            && account.FundId == expected.FundId && account.Currency == "USD").ToArray();
        if (cashRows.Length != 1 || !broker.Complete || broker.AccountAlias != expected.BrokerAccount
            || broker.CashBalance != cashRows[0].Balance || journals.Sum(row => row.CashDeltaUsd) != cashRows[0].Balance
            || journals.Sum(row => row.GrossDeltaUsd) != after.Value.Metrics.PnlAmount
            || journals.Sum(row => row.FeeDeltaUsd) != after.Value.Metrics.TradeCommission)
            throw new InvalidDataException("BACKTEST.RESULTS.INDEPENDENT_FINANCIAL_OBSERVATIONS_DIFFER");
        var quantities = tradeFacts.SelectMany(trade => trade.OpeningFills.Concat(trade.ClosingFills))
            .GroupBy(fill => fill.ContractId).ToDictionary(group => group.Key, group => group.Sum(fill => fill.SignedQuantity), StringComparer.Ordinal);
        var brokerQuantities = broker.Positions.GroupBy(position => position.ContractId)
            .ToDictionary(group => group.Key, group => group.Sum(position => position.SignedQuantity), StringComparer.Ordinal);
        if (quantities.Keys.Concat(brokerQuantities.Keys).Distinct(StringComparer.Ordinal)
            .Any(contract => quantities.GetValueOrDefault(contract) != brokerQuantities.GetValueOrDefault(contract)))
            throw new InvalidDataException("BACKTEST.RESULTS.POSITION_COMMIT_PENDING_OR_FOREIGN");
        if (terminal && (final is not { Reconciled: true } || final.FinancialRevision != after.FinancialRevision
            || final.EmulatorCashUsd != broker.CashBalance || final.GrossPnlUsd != after.Value.Metrics.PnlAmount
            || final.CommissionsUsd != after.Value.Metrics.TradeCommission || final.EstablishedTrades != tradeFacts.Length))
            throw new InvalidDataException("BACKTEST.RESULTS.FINAL_RECONCILIATION_DIFFERS");
        var coverage = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["consistency"] = terminal ? "Drained actual financial reconciliation; exact ledger revision and independently verified accepted trade fills."
                : "Independent read-only ledger and trade observations; not an atomic cross-store snapshot. Financial revision checked before and after.",
            ["periodLedger"] = "Complete original journal deltas pinned to stated financial revision; original value dates and reversal deltas preserved.",
            ["closedEquityDrawdown"] = "Verified accepted closed-trade net cashflows; not intratrade, sampled or tick-exact marked drawdown.",
            ["dailyEquity"] = "Only completed eligible sessions with verified flat accepted position exposure and owning ledger cash qualify; nonflat marked equity unavailable.",
            ["tradeSourceObservation"] = $"Immutable accepted-fill facts verified at ledger revision {before.FinancialRevision}; source observation {(reload ? ended : cachedTradeObservedAt):O}. Current broker exposure/cash separately rechecked.",
            ["eligibleDailySessions"] = $"{expected.Sessions.Count(session => session.DailyReturnEligible)} of {expected.Sessions.Length} configured intervals cover a complete exchange session; partial controlled/technical intervals are excluded from daily-return statistics.",
            ["sourceRead"] = $"Actual logical observations from {started:O} through {ended:O}; broker observation {broker.AsOfUtc:O}."
        };
        var publication = new BacktestingResultsScope(expected.RunId, expected.Generation, expected.RequestSha256,
            expected.TargetRegistrySha256, expected.SourceManifestSha256, expected.StrategyPresetSha256,
            expected.PortfolioId, expected.FundId, "", ended, ended, after.FinancialRevision,
            terminal ? "DrainedReconciledFinancialAndVerifiedAcceptedFills.v1" : "IndependentReadOnlyOwningObservations.v1",
            started, ended, terminal, coverage);
        var result = new BacktestingResultsData(1, publication, expected.Sessions, tradeFacts, journals,
            DailyEquity(ended, tradeFacts, journals, before.FinancialRevision), true);
        result = result with { Scope = result.Scope with { Revision = BacktestingResultsDataReader.Revision(result) } };
        BacktestingResultsDataReader.Validate(result, expected.RunId, expected.Generation);
        cachedJournals = journals; cachedTrades = tradeFacts; cachedRevision = before.FinancialRevision;
        if (reload) cachedTradeObservedAt = ended;
        return result;
    }

    async Task<ResultJournalFact[]> Journals(long revision, DateTimeOffset cutoff, CancellationToken token)
    {
        var result = new List<ResultJournalFact>(); long cursorRevision = 0, cursorJournal = 0;
        var opening = 0;
        for (var page = 0; page < 2048; page++)
        {
            var rows = await portfolio.ReadFinancialChartHistoryAsync(new(expected.PortfolioId, expected.BookId,
                expected.FundId, expected.CashAccountId, expected.RealizedAccountId, expected.CommissionAccountId,
                cutoff.UtcDateTime, cursorRevision, cursorJournal, revision, 512), token).ConfigureAwait(false);
            if (rows.Count > 512) throw new InvalidDataException("BACKTEST.RESULTS.JOURNAL_PAGE_BOUND");
            foreach (var row in rows)
            {
                if (row.SnapshotRevision != revision || row.FinancialRevision > revision || row.Transaction.ValueDate == default
                    || row.Transaction.BookId != expected.BookId || row.Transaction.FundId != expected.FundId
                    || row.Transaction.Currency != "USD" || row.CommittedAtUtc.Kind != DateTimeKind.Utc
                    || row.CommittedAtUtc > cutoff.UtcDateTime || row.FinancialRevision < cursorRevision
                    || row.FinancialRevision == cursorRevision && row.JournalId <= cursorJournal)
                    throw new InvalidDataException("BACKTEST.RESULTS.JOURNAL_SCOPE_OR_CURSOR_CHANGED");
                if (row.OperationId == expected.OpeningOperationId)
                {
                    if (row.CashDeltaUsd != expected.InitialCapitalUsd) throw new InvalidDataException("BACKTEST.RESULTS.OPENING_CAPITAL_DIFFERS");
                    opening++;
                }
                cursorRevision = row.FinancialRevision; cursorJournal = row.JournalId;
                result.Add(new(row.JournalId, row.FinancialRevision, row.Transaction.ValueDate,
                    new(row.CommittedAtUtc), row.RealizedPnlDeltaUsd, row.CommissionDeltaUsd, row.CashDeltaUsd,
                    row.CashDeltaUsd - row.RealizedPnlDeltaUsd + row.CommissionDeltaUsd
                        - (row.OperationId == expected.OpeningOperationId ? expected.InitialCapitalUsd : 0)));
            }
            if (rows.Count < 512)
            {
                if (opening != 1) throw new InvalidDataException("BACKTEST.RESULTS.EXACT_OPENING_JOURNAL_MISSING");
                return result.ToArray();
            }
        }
        throw new InvalidDataException("BACKTEST.RESULTS.COMPLETE_JOURNAL_SCAN_BOUND");
    }

    async Task<ResultTradeFact[]> Trades(DateTimeOffset cutoff, CancellationToken token)
    {
        if (singleActor is not null) return await singleActor.ReadAsync(cutoff,token).ConfigureAwait(false);
        var result = new List<ResultTradeFact>(); byte[]? cursor = null;
        var executions = new Dictionary<Guid, (TradeOrderId Order, IReadOnlyList<ExecutionFillEvidence> Fills)>();
        foreach (var session in expected.Sessions.Where(session => session.StartUtc <= cutoff))
        {
            int afterOrder = 0; var afterAttempt = Guid.Empty;
            for (var page = 0; page < 128; page++)
            {
                var rows = await trades.GetFundOrderFillsAsync(expected.PortfolioId, expected.FundId,
                    session.ValueDate, afterOrder, afterAttempt, token).ConfigureAwait(false);
                foreach (var row in rows.Where(row => row.ExecutionAttemptId != Guid.Empty))
                    if (!executions.TryAdd(row.ExecutionAttemptId, (new(expected.PortfolioId, expected.FundId, row.OrderId), row.Fills)))
                        throw new InvalidDataException("BACKTEST.RESULTS.DUPLICATE_EXECUTION_ATTEMPT");
                if (rows.Length < FundOrderFillsRow.PageSize) break;
                var tail = rows[^1];
                if (tail.OrderId == afterOrder && tail.ExecutionAttemptId == afterAttempt || page == 127)
                    throw new InvalidDataException("BACKTEST.RESULTS.COMPLETE_ORDER_SCAN_BOUND");
                afterOrder = tail.OrderId; afterAttempt = tail.ExecutionAttemptId;
            }
        }
        var verifier = new ReplayTradeRoundTripVerifier(events, trades);
        var discovered = new HashSet<TradeEntityId>();
        for (var page = 0; page < 64; page++)
        {
            var rows = await trades.GetEstablishedTradesAsync(expected.PortfolioId, expected.FundId, TradeStrategyKind.FuturesOutright,
                expected.Sessions.Min(session => session.StartUtc).UtcDateTime, cutoff.UtcDateTime, 128, cursor, token).ConfigureAwait(false);
            foreach (var historical in rows.Items)
            {
                if (!discovered.Add(historical.Id)) continue;
                // History is the bounded discovery index, not the current lifecycle authority.
                var trade = await trades.GetEstablishedTradeAsync(historical.Id, token).ConfigureAwait(false)
                    ?? throw new InvalidDataException("BACKTEST.RESULTS.CURRENT_TRADE_PENDING");
                if (trade.Id != historical.Id || trade.OriginalFills.Concat(trade.ClosingFills).Any(fill => fill.FilledAtUtc > cutoff.UtcDateTime))
                    throw new InvalidDataException("BACKTEST.RESULTS.CURRENT_TRADE_AFTER_CAPTURE");
                var workflow = await verifier.ResolveOpeningWorkflowIdAsync(trade, token).ConfigureAwait(false);
                if (workflow is null || trade.Id.PortfolioId != expected.PortfolioId || trade.Id.FundId != expected.FundId
                    || trade.Legs.Length != 1 || trade.Legs[0].CashMultiplier != 50 || !ReplayTradeRoundTripVerifier.HasValidFillShape(trade, expected.CommissionPerSideUsd))
                    throw new InvalidDataException("BACKTEST.RESULTS.ACCEPTED_TRADE_PROVENANCE_UNAVAILABLE");
                var id = StrategyPositionId.Create(trade.Id, trade.StrategyKind);
                var position = await trades.GetStrategyPositionAsync(id, token).ConfigureAwait(false);
                var quantity = trade.OriginalFills.Concat(trade.ClosingFills).Sum(fill => fill.SignedQuantity);
                if (position is null || position.Id != id || position.IsOpen != (quantity != 0))
                    throw new InvalidDataException($"BACKTEST.RESULTS.CANONICAL_POSITION_PENDING:expected={id.Format()};actual={position?.Id.Format() ?? "missing"};open={position?.IsOpen};acceptedSignedQuantity={quantity}");
                foreach (var group in trade.ClosingFills.GroupBy(fill => fill.ExecutionAttemptId))
                {
                    if (!executions.TryGetValue(group.Key, out var row)) throw new InvalidDataException("BACKTEST.RESULTS.CLOSING_EXECUTION_MISSING");
                    var execution = await trades.GetOrderExecutionAsync(row.Order, group.Key, token).ConfigureAwait(false);
                    if (execution is not { PositionType: TradeOrderPositionType.Closing } || execution.TargetPositionId != id
                        || execution.Order.TargetPositionId != id || execution.Order.BoundExecutionAttemptId != group.Key
                        || execution.Order.BoundExecutionChannel != execution.Channel
                        || execution.Order.ExecutionBoundAtUtc is not { Kind: DateTimeKind.Utc }
                        || execution.OrderRevision != execution.Order.Revision
                        || !MessagePackSerializer.Serialize(execution.Components).SequenceEqual(MessagePackSerializer.Serialize(execution.Order.Components))
                        || group.Any(fill => !execution.Fills.Any(accepted => MessagePackSerializer.Serialize(accepted).SequenceEqual(MessagePackSerializer.Serialize(fill)))))
                        throw new InvalidDataException("BACKTEST.RESULTS.CLOSING_TARGET_OR_ACCEPTED_FILL_DIFFERS");
                }
                var entry = trade.DailyFuturesEntry!;
                ResultFillFact Fill(ExecutionFillEvidence fill) => new(fill.ExecutionFillId, fill.ExecutionAttemptId,
                    fill.ComponentId, fill.TradeLegId, fill.ExternalExecutionId, fill.ContractId, fill.SignedQuantity,
                    fill.Price, fill.Commission, new(fill.FilledAtUtc));
                result.Add(new(id.Format(), trade.Id.Format(), trade.ExecutionAttemptId, entry.EsDaily!.Decision.Policy,
                    trade.Legs[0].ContractId, trade.Legs[0].CashMultiplier, entry.EsDaily.Decision.Id, workflow.Value,
                    entry.EsDaily.DetectorPolicy, entry.ValueDate, trade.OriginalFills.Select(Fill).ToArray(), trade.ClosingFills.Select(Fill).ToArray())
                { ExecutionContext = ReplayResultsExecutionContext.Capture(trade, position, workflow.Value, cutoff) });
            }
            cursor = rows.PagingState;
            if (cursor is null) return result.ToArray();
        }
        throw new InvalidDataException("BACKTEST.RESULTS.COMPLETE_TRADE_SCAN_BOUND");
    }

    ResultDailyEquityFact[] DailyEquity(DateTimeOffset cutoff, ResultTradeFact[] tradeFacts, ResultJournalFact[] journals, long revision)
    {
        var result = new List<ResultDailyEquityFact>();
        foreach (var session in expected.Sessions.Where(session => session.DailyReturnEligible && session.EndExclusiveUtc <= cutoff).OrderBy(session => session.ValueDate))
        {
            var beginning = session.ValueDate == expected.Sessions.Min(value => value.ValueDate) ? expected.InitialCapitalUsd
                : journals.Where(journal => journal.ValueDate < session.ValueDate).Sum(journal => journal.CashDeltaUsd);
            var flat = tradeFacts.SelectMany(trade => trade.OpeningFills.Concat(trade.ClosingFills))
                .Where(fill => fill.FilledAtUtc <= session.EndExclusiveUtc).GroupBy(fill => fill.ContractId).All(group => group.Sum(fill => fill.SignedQuantity) == 0);
            var ending = journals.Where(journal => journal.ValueDate <= session.ValueDate).Sum(journal => journal.CashDeltaUsd);
            var proof = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
                { expected.RunId, expected.Generation, revision, session.ValueDate, beginning, ending, flat,
                    Trades = tradeFacts.Select(trade => trade.TradeId).ToArray() }, BacktestingResultsDataReader.Json)));
            var flow = journals.Where(journal => journal.ValueDate == session.ValueDate).Sum(journal => journal.ExternalFlowUsd);
            result.Add(new(session.ValueDate, beginning, ending, flow, flat, flat ? "VerifiedFlatEodCash.v1" : "UnqualifiedMarkedEquity", proof));
        }
        return result.ToArray();
    }
}
