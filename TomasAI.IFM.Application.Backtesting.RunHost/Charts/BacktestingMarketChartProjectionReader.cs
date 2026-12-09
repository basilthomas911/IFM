using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.RunHost.Charts;

/// <summary>Only owning committed read contexts. No actor request, replay ticket,
/// quote/provider operation, indicator calculation or account refresh occurs here.</summary>
public sealed class BacktestingMarketChartProjectionReader(IMarketDataDbReadContext store,
    Func<BacktestingChartReadContext, CancellationToken, Task<object?>>? financial = null, Action? resetFinancial = null) : IBacktestingChartProjectionReader
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
    readonly Dictionary<Guid, HashSet<string>> financialPoints = [];
    public void Reset() { financialPoints.Clear(); resetFinancial?.Invoke(); }

    public async Task<BacktestingChartProjectionBatch> ReadAsync(BacktestingChartReadContext context,
        CommittedMarketChartCursor? after, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrWhiteSpace(context.Contract) || context.LogicalUtc.Offset != TimeSpan.Zero || limit is < 1 or > 2048
            || after is not null && (after.SourceUtc.Offset != TimeSpan.Zero || after.Kind.Length > 32 || after.Identity.Length > 512))
            throw new ArgumentException("An exact bounded committed chart page is required.");
        var rows = await store.ReadCommittedMarketChartPageAsync(context.Contract, context.ValueDate,
            context.LogicalUtc, after, limit, cancellationToken).ConfigureAwait(false);
        if (rows.Count > limit) throw new InvalidDataException("BACKTEST.CHARTS.READ_BOUND");
        List<BacktestingChartPoint> points = [];
        foreach (var row in rows)
        {
            if (row.SourceUtc > context.LogicalUtc) throw new InvalidDataException("BACKTEST.CHARTS.FUTURE_SOURCE");
            using var json = JsonDocument.Parse(row.PayloadJson);
            var payload = json.RootElement;
            var timeframe = Text(payload, "timeperiod"); var configuration = Text(payload, "configurationid");
            var prefix = string.Join(" / ", new[] { timeframe, configuration }.Where(v => v.Length != 0));
            void Add(string chart, string key, string name, string color, string? label = null)
            {
                if (payload.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number
                    && value.TryGetDouble(out var number) && double.IsFinite(number))
                    points.Add(new($"{context.SessionEpoch:N}/{row.Kind}/{row.Identity}/{key}", chart,
                        prefix.Length == 0 ? name : prefix + " / " + name, color, row.SourceUtc, number, label));
            }
            switch (row.Kind)
            {
                case "price": Add("price", "closeprice", "ES close", "#61afef"); break;
                case "iti":
                    Add("iti", "intrinsicprice", "ITI", "#e5c07b", Text(payload, "intrinsictimemode") + " / " + Text(payload, "intrinsictimetrend"));
                    Add("iti", "trendextreme", "Extreme", "#98c379"); Add("iti", "trendreversal", "Reversal", "#e06c75"); break;
                case "ema":
                    Add("ema", "ema10", "EMA10", "#56b6c2"); Add("ema", "ema20", "EMA20", "#98c379");
                    Add("ema", "ema50", "EMA50", "#e5c07b"); Add("ema", "ema200", "EMA200", "#c678dd"); break;
                case "atr": Add("atr", "atrvalue", "ATR", "#e5c07b"); break;
                case "adx":
                    Add("adx", "adxvalue", "ADX", "#c678dd"); Add("adx", "plusdi", "+DI", "#98c379"); Add("adx", "minusdi", "−DI", "#e06c75"); break;
                case "vwap": Add("vwap", "vwap", "VWAP", "#56b6c2"); Add("vwap", "lastprice", "ES last", "#61afef"); break;
            }
        }
        var outlook = await store.GetMarketOutlookSnapshotAsync(context.Contract, context.ValueDate, cancellationToken).ConfigureAwait(false);
        var missing = new Dictionary<string, string>(StringComparer.Ordinal);
        object? observed = null;
        if (outlook is not null && outlook.ValueDate == context.ValueDate
            && outlook.MarketDataAsOfUtc <= context.LogicalUtc.UtcDateTime && outlook.UpdatedAtUtc <= context.LogicalUtc.UtcDateTime)
            observed = JsonSerializer.SerializeToElement(outlook, Json);
        else missing["marketOutlook"] = "No committed Market Outlook snapshot at the captured logical time.";
        if (outlook?.VixFuturesPrice is null) missing["vx"] = "No recorded VX futures coverage in this run; no VIX spot substitute.";
        var calendar = await store.GetEconomicCalendarsAsync(context.ValueDate.ToDateTime(TimeOnly.MinValue), "US", cancellationToken).ConfigureAwait(false);
        var known = calendar.Where(value => value.CreatedOn <= context.LogicalUtc.UtcDateTime).Select(value => (object)new
        { value.EventDate, value.CountryCode, value.EventName, value.Actual, value.Forecast, value.Prior, value.Impact, value.CreatedOn }).ToArray();
        if (known.Length == 0) missing["calendar"] = "No committed calendar events known at the captured logical time.";
        object? financialSnapshot = null;
        bool financialHasMore = false; string? financialProgress = null;
        if (financial is null) missing["financial"] = "Financial observer is not composed for this run.";
        else
        {
            financialSnapshot = await financial(context, cancellationToken).ConfigureAwait(false);
            if (financialSnapshot is BacktestingFinancialChartObservation actual)
            {
                financialHasMore = !actual.JournalHistoryComplete;
                financialProgress = actual.HistoryProgressIdentity;
                if (financialHasMore) missing["financialHistoryCompleteness"] = "Bounded committed journal history has additional unread pages.";
                if (!financialPoints.TryGetValue(context.SessionEpoch, out var seen)) financialPoints.Add(context.SessionEpoch, seen = []);
                foreach (var point in actual.History.Where(point => point.SourceUtc <= context.LogicalUtc
                    && TomasAI.IFM.Domain.MarketData.Shared.FuturesTradingValueDate.GetOperational(point.SourceUtc) == context.ValueDate))
                    if (seen.Add(point.Identity)) points.Add(point);
                foreach (var gap in actual.Coverage.Where(pair => pair.Value.StartsWith("NoCoverage", StringComparison.Ordinal))) missing[gap.Key] = gap.Value;
                var current = actual.CurrentSession;
                var eligible = current is not null && current.RunId == context.RunId && current.Generation == context.Generation
                    && current.WorkerGeneration == context.WorkerGeneration && current.SessionEpoch == context.SessionEpoch
                    && current.Contract == context.Contract && current.ValueDate == context.ValueDate
                    && current.ValueDate == TomasAI.IFM.Domain.MarketData.Shared.FuturesTradingValueDate.GetOperational(current.LogicalUtc)
                    && context.LogicalUtc <= current.LogicalUtc && actual.AsOfUtc <= current.LogicalUtc
                    && actual.MarketHistoryThroughUtc == context.LogicalUtc;
                if (!eligible) { financialSnapshot = null; missing["currentFinancial"] = "Current financial observation is unavailable for this exact active run/session/date. Historical market and journal cutoffs remain unchanged."; }
                else financialSnapshot = actual with { History = [] };
            }
        }
        var last = rows.LastOrDefault();
        return new(last is null ? after : new(last.SourceUtc, last.Kind, last.Identity), rows.Count == limit,
            points.ToArray(), observed, known, financialSnapshot, missing, rows.Count, financialHasMore, financialProgress);
    }
    static string Text(JsonElement row, string field) => row.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
}
