using System.Globalization;

namespace TomasAI.IFM.Application.Backtesting.ResultViews;

/// <summary>Pure accepted-fill projection at the selected immutable cutoff. Does not infer indicators or exit intent.</summary>
public static class BacktestingResultExecutionAccounting
{
    public static BacktestingResultExecutionContext Capture(ResultTradeFact trade, DateTimeOffset cutoff)
    {
        BacktestingResultMetrics.Validate(trade);
        var opening = trade.OpeningFills.Where(fill => fill.FilledAtUtc <= cutoff).ToArray();
        var closing = trade.ClosingFills.Where(fill => fill.FilledAtUtc <= cutoff).ToArray();
        if (opening.Length == 0) throw new InvalidDataException("BACKTEST.RESULTS.OPENING_FILL_AFTER_CUTOFF");
        var opened = opening.Sum(fill => Math.Abs(fill.SignedQuantity)); var closed = closing.Sum(fill => Math.Abs(fill.SignedQuantity));
        var entry = opening.Sum(fill => fill.Price * Math.Abs(fill.SignedQuantity)) / opened;
        var exit = closed == 0 ? (decimal?)null : closing.Sum(fill => fill.Price * Math.Abs(fill.SignedQuantity)) / closed;
        var gross = closed == 0 ? 0 : (exit!.Value - entry) * Math.Sign(opening[0].SignedQuantity) * closed * trade.CashMultiplier;
        var fees = opening.Concat(closing).Sum(fill => fill.CommissionUsd); var net = gross - fees;
        var context = trade.ExecutionContext ?? new BacktestingResultExecutionContext
        {
            AtDc = Unavailable("Frozen DC context is absent from this retained observation."),
            AtEntry = Unavailable("Qualified indicator context at first accepted opening fill was not captured."),
            Coverage = new Dictionary<string, string> { ["decisionContext"] = "Unavailable in this retained observation; accepted-fill accounting remains qualified." }
        };
        var monitorVisible = context.PositionObservedAtUtc is { } observed && observed <= cutoff;
        var exitVisible = monitorVisible && context.ExitReasonAtUtc is { } exited && exited <= cutoff;
        return context with
        {
            EntryPrice = Number(entry), ExitPrice = exit is null ? null : Number(exit.Value),
            FirstEntryAtUtc = opening.Min(fill => fill.FilledAtUtc), LastEntryAtUtc = opening.Max(fill => fill.FilledAtUtc),
            FirstExitAtUtc = closing.Length == 0 ? null : closing.Min(fill => fill.FilledAtUtc),
            FinalExitAtUtc = opened == closed ? closing.Max(fill => fill.FilledAtUtc) : null,
            OpeningQuantity = opened, ClosingQuantity = closed, GrossUsd = Number(gross), FeesUsd = Number(fees), NetUsd = Number(net),
            Outcome = opened == closed ? net > 0 ? "Win" : net < 0 ? "Loss" : "Breakeven" : null,
            ExitReason = exitVisible ? context.ExitReason : null, ExitReasonAtUtc = exitVisible ? context.ExitReasonAtUtc : null,
            CurrentStopPrice = monitorVisible ? context.CurrentStopPrice : null,
            PositionObservedAtUtc = monitorVisible ? context.PositionObservedAtUtc : null
        };
    }
    public static BacktestingResultIndicatorContext Unavailable(string reason)
        => new("Unavailable", null, null, null, null, null, null, null, null, null, reason);
    static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
}
