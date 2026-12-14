using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace TomasAI.IFM.Application.Backtesting.ResultViews;

public sealed record BacktestingResultSession(DateOnly ValueDate, DateTimeOffset StartUtc, DateTimeOffset EndExclusiveUtc, bool DailyReturnEligible = false);
public sealed record BacktestingResultsData(int Version, BacktestingResultsScope Scope,
    BacktestingResultSession[] Sessions, ResultTradeFact[] Trades, ResultJournalFact[] Journals,
    ResultDailyEquityFact[] DailyEquity, bool CompleteLedgerHistory);

/// <summary>Pure backend navigation over an immutable committed observation. No database, actor or UI arithmetic.</summary>
public static class BacktestingResultsDataReader
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public const int MaximumBytes = 32 * 1024 * 1024;
    sealed record Cursor(Guid RunId, long Generation, string Revision, string Kind, string Filter, int Offset);
    public static string Revision(BacktestingResultsData data)
        => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            data with { Scope = data.Scope with { Revision = "" } }, Json)));

    public static void Validate(BacktestingResultsData data, Guid runId, long generation)
    {
        if (data.Version != 1 || data.Scope.RunId != runId || data.Scope.Generation != generation
            || data.Scope.Revision.Length != 64 || Revision(data) != data.Scope.Revision
            || data.Trades.Length > 8192 || data.Trades.Sum(trade => trade.OpeningFills.Length + trade.ClosingFills.Length) > 65536
            || data.Sessions.Length is < 1 or > 2048 || data.Scope.ThroughLogicalUtc.Offset != TimeSpan.Zero
            || runId == Guid.Empty || generation <= 0 || data.Scope.PortfolioId <= 0 || data.Scope.FundId <= 0
            || data.Scope.FinancialRevision <= 0 || data.Scope.SourceReadStartedUtc > data.Scope.SourceReadEndedUtc
            || data.Scope.SourceReadEndedUtc > data.Scope.ThroughLogicalUtc
            || new[] { data.Scope.RequestSha256, data.Scope.TargetRegistrySha256, data.Scope.SourceManifestSha256,
                data.Scope.StrategyPresetSha256 }.Any(hash => hash.Length != 64 || !hash.All(char.IsAsciiHexDigitLower))
            || data.Sessions.Select(session => session.ValueDate).Distinct().Count() != data.Sessions.Length
            || data.Sessions.Any(session => session.ValueDate == default || session.StartUtc >= session.EndExclusiveUtc
                || session.StartUtc.Offset != TimeSpan.Zero || session.EndExclusiveUtc.Offset != TimeSpan.Zero))
            throw new InvalidDataException("BACKTEST.RESULTS.SNAPSHOT_FENCED");
        _ = Metrics(data, data.Sessions.Min(session => session.ValueDate), data.Sessions.Max(session => session.ValueDate));
    }

    public static BacktestingResultsIndexPage Index(BacktestingResultsData data, string parent = "root", string? after = null, int limit = 128)
    {
        Bounds(limit); var available = data.Sessions.Where(session => session.StartUtc <= data.Scope.ThroughLogicalUtc).ToArray();
        var parentDates = Dates(data, parent == "root" ? "run" : parent);
        var keys = parent == "root" ? available.Select(session => session.ValueDate.ToString("yyyy", CultureInfo.InvariantCulture))
            : parent.Length == 4 ? parentDates.Select(session => session.ValueDate.ToString("yyyy-MM", CultureInfo.InvariantCulture))
            : parent.Length == 7 ? parentDates.Select(session => session.ValueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            : throw new ArgumentException("BACKTEST.RESULTS.PERIOD_INVALID");
        var offset = Offset(data, after, "index", parent);
        var nodes = keys.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (offset > nodes.Length) throw new ArgumentException("BACKTEST.RESULTS.CURSOR_FENCED");
        var page = nodes.Skip(offset).Take(limit).Select(key =>
        {
            var sessions = Dates(data, key); var first = sessions.Min(session => session.ValueDate); var last = sessions.Max(session => session.ValueDate);
            return new BacktestingResultsNode(key, key, key.Length == 4 ? "Year" : key.Length == 7 ? "Month" : "Day", key,
                sessions.Min(session => session.StartUtc), sessions.Max(session => session.EndExclusiveUtc), key.Length != 10,
                Positions(data, key, "all", null, 128, all: true).Positions.Length, Metrics(data, first, last));
        }).ToArray();
        return new(1, data.Scope, "Ready", null, Metrics(data, parentDates.Min(session => session.ValueDate),
            parentDates.Max(session => session.ValueDate)), page, Next(data, offset, page.Length, nodes.Length, "index", parent));
    }

    public static BacktestingResultsPositionPage Positions(BacktestingResultsData data, string period, string state = "all",
        string? after = null, int limit = 128, bool all = false)
    {
        Bounds(limit); if (state is not ("all" or "open" or "closed")) throw new ArgumentException("BACKTEST.RESULTS.STATE_INVALID");
        var sessions = Dates(data, period); var first = sessions.Min(session => session.ValueDate); var last = sessions.Max(session => session.ValueDate);
        var cutoff = Cutoff(data, sessions); var filter = period + "/" + state;
        var rows = data.Trades.Select(trade => Summary(trade, cutoff)).OfType<BacktestingResultPosition>()
            .Where(position => position.Status is "Open" or "PartiallyClosed" ? state != "closed"
                : state != "open" && position.CloseValueDate >= first && position.CloseValueDate <= last)
            .OrderBy(position => position.OpenedAtUtc).ThenBy(position => position.PositionId, StringComparer.Ordinal).ToArray();
        var offset = Offset(data, after, "positions", filter);
        if (offset > rows.Length) throw new ArgumentException("BACKTEST.RESULTS.CURSOR_FENCED");
        var page = all ? rows : rows.Skip(offset).Take(limit).ToArray();
        return new(1, data.Scope, "Ready", null, period, state, Metrics(data, first, last), page,
            all ? null : Next(data, offset, page.Length, rows.Length, "positions", filter))
        {
            SelectedDayInterval = sessions.Length == 1
                ? new(sessions[0].ValueDate, sessions[0].StartUtc, sessions[0].EndExclusiveUtc) : null
        };
    }

    public static BacktestingResultsPositionDetail Detail(BacktestingResultsData data, string positionId, string period)
    {
        var sessions = Dates(data, period); var cutoff = Cutoff(data, sessions);
        var trade = data.Trades.SingleOrDefault(value => value.PositionId == positionId)
            ?? throw new ArgumentException("BACKTEST.RESULTS.POSITION_FENCED");
        var position = Summary(trade, cutoff) ?? throw new ArgumentException("BACKTEST.RESULTS.POSITION_FENCED");
        if (position.Status == "Closed" && (position.CloseValueDate < sessions.Min(session => session.ValueDate)
            || position.CloseValueDate > sessions.Max(session => session.ValueDate)))
            throw new ArgumentException("BACKTEST.RESULTS.POSITION_FENCED");
        var fills = trade.OpeningFills.Select(fill => (fill, "Opening")).Concat(trade.ClosingFills.Select(fill => (fill, "Closing")))
            .Where(item => item.fill.FilledAtUtc <= cutoff).OrderBy(item => item.fill.FilledAtUtc)
            .Select(item => new BacktestingResultFill(item.fill.ExecutionFillId, item.fill.ExecutionAttemptId, item.fill.ComponentId,
                item.fill.TradeLegId, item.fill.ExternalExecutionId, item.fill.ContractId, item.Item2, item.fill.SignedQuantity,
                Number(item.fill.Price), Number(item.fill.CommissionUsd), item.fill.FilledAtUtc)).ToArray();
        return new(1, data.Scope, "Ready", null, period, position, trade.DecisionId, trade.OpeningWorkflowId,
            trade.DetectorPolicy, cutoff, Number(trade.CashMultiplier), fills, new Dictionary<string, string>
            {
                ["positionStatus"] = "Accepted committed fill exposure at selected period end; knowledge through the publication cutoff.",
                ["journalReferences"] = "NoCoverage: per-position journal links are not projected by this Results version.",
                ["positionTransitions"] = "NoCoverage: complete canonical transition history is not included; accepted fills and verified current source are retained.",
                ["exitReason"] = position.ExecutionContext?.ExitReason is not null
                    ? "Committed canonical ES/Daily monitoring intent, bound to the accepted opening fill and frozen decision; selected-cutoff fenced."
                    : "Unavailable at this cutoff or absent from the original canonical position observation.",
                ["dcIndicators"] = position.ExecutionContext?.AtDc?.Availability == "Available"
                    ? "Frozen exact committed decision indicator receipts; not current indicator state." : "Unavailable in original decision evidence.",
                ["entryIndicators"] = "Unavailable unless captured in original accepted-fill evidence; never reconstructed from current indicators.",
                ["markedPnl"] = "NoCoverage: historical marked P&L is not reconstructed from current quotes or charts."
            });
    }

    static BacktestingResultPosition? Summary(ResultTradeFact trade, DateTimeOffset cutoff)
    {
        BacktestingResultMetrics.Validate(trade);
        var opening = trade.OpeningFills.Where(fill => fill.FilledAtUtc <= cutoff).ToArray();
        if (opening.Length == 0) return null;
        var closed = BacktestingResultMetrics.ClosedAt(trade, cutoff);
        var remaining = opening.Sum(fill => fill.SignedQuantity) + trade.ClosingFills.Where(fill => fill.FilledAtUtc <= cutoff).Sum(fill => fill.SignedQuantity);
        var metrics = BacktestingResultMetrics.Calculate([trade], [], cutoff, null, null, false, Operational);
        return new(trade.PositionId, trade.TradeId, trade.OpeningExecutionAttemptId, trade.Policy, trade.ContractId,
            opening[0].SignedQuantity > 0 ? "Long" : "Short", closed is null ? trade.ClosingFills.Any(fill => fill.FilledAtUtc <= cutoff) ? "PartiallyClosed" : "Open" : "Closed",
            Math.Abs(opening.Sum(fill => fill.SignedQuantity)), Math.Abs(remaining), opening.Min(fill => fill.FilledAtUtc),
            closed?.ClosedAtUtc, trade.EntryValueDate, closed is null ? null : Operational(closed.ClosedAtUtc), metrics)
        { ExecutionContext = BacktestingResultExecutionAccounting.Capture(trade, cutoff) };
    }
    static DateOnly Operational(DateTimeOffset at) => TomasAI.IFM.Domain.MarketData.Shared.FuturesTradingValueDate.GetOperational(at);
    static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
    static IReadOnlyDictionary<string, BacktestingResultMetric> Metrics(BacktestingResultsData data, DateOnly first, DateOnly last)
        => BacktestingResultMetrics.Calculate(data.Trades, data.Journals, data.Scope.ThroughLogicalUtc, first, last,
            data.CompleteLedgerHistory, Operational,
            data.Sessions.Where(session => session.DailyReturnEligible && session.EndExclusiveUtc <= data.Scope.ThroughLogicalUtc).Select(session => session.ValueDate).ToArray(), data.DailyEquity);
    static DateTimeOffset Cutoff(BacktestingResultsData data, BacktestingResultSession[] sessions)
        => sessions.Max(session => session.EndExclusiveUtc) < data.Scope.ThroughLogicalUtc ? sessions.Max(session => session.EndExclusiveUtc) : data.Scope.ThroughLogicalUtc;
    static BacktestingResultSession[] Dates(BacktestingResultsData data, string period)
    {
        var valid = period == "run" || period.Length == 4 && int.TryParse(period, out _)
            || period.Length == 7 && DateOnly.TryParseExact(period + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            || period.Length == 10 && DateOnly.TryParseExact(period, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
        if (!valid) throw new ArgumentException("BACKTEST.RESULTS.PERIOD_INVALID");
        var sessions = data.Sessions.Where(session => session.StartUtc <= data.Scope.ThroughLogicalUtc
            && (period == "run" || session.ValueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture).StartsWith(period, StringComparison.Ordinal))).ToArray();
        return sessions.Length != 0 ? sessions : throw new ArgumentException("BACKTEST.RESULTS.PERIOD_FENCED");
    }
    static void Bounds(int limit) { if (limit is < 1 or > 128) throw new ArgumentOutOfRangeException(nameof(limit)); }
    static int Offset(BacktestingResultsData data, string? after, string kind, string filter)
    {
        if (after is null) return 0;
        try
        {
            if (after.Length > 2048) throw new ArgumentException("BACKTEST.RESULTS.CURSOR_FENCED");
            var cursor = JsonSerializer.Deserialize<Cursor>(Convert.FromBase64String(after), Json);
            if (cursor is null || cursor.RunId != data.Scope.RunId || cursor.Generation != data.Scope.Generation
                || cursor.Revision != data.Scope.Revision || cursor.Kind != kind || cursor.Filter != filter || cursor.Offset < 0)
                throw new ArgumentException("BACKTEST.RESULTS.CURSOR_FENCED");
            return cursor.Offset;
        }
        catch (Exception error) when (error is FormatException or JsonException) { throw new ArgumentException("BACKTEST.RESULTS.CURSOR_FENCED", error); }
    }
    static string? Next(BacktestingResultsData data, int offset, int count, int total, string kind, string filter)
        => offset + count < total ? Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(
            new Cursor(data.Scope.RunId, data.Scope.Generation, data.Scope.Revision, kind, filter, offset + count), Json)) : null;
}
