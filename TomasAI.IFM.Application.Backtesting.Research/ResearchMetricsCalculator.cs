namespace TomasAI.IFM.Application.Backtesting.Research;

public abstract record ResearchMetricsObservation;
public sealed record ResearchFillObservation(ResearchFill Fill) : ResearchMetricsObservation;
public sealed record ResearchMarkObservation(ResearchPricePoint Mark, DateOnly ValueDate) : ResearchMetricsObservation;
public sealed record ResearchDayObservation(DateOnly ValueDate, bool Complete, string? UnavailableReason = null) : ResearchMetricsObservation;
public sealed record ResearchMetricsCalculation(IReadOnlyDictionary<string, ResearchMetric> Metrics,
    ResearchTrade[] Positions, ResearchDailyEquity[] DailyEquity);

/// <summary>Streaming offline period/policy calculation through exactly the same reducer.
/// Caller selects a declared scope and supplies its complete ordered fills/marks/days.
/// Cross-period inventory must not be invented: an unmatched close fails closed.</summary>
public static class ResearchMetricsCalculator
{
    public static ResearchMetricsCalculation Calculate(decimal initialCapital, DateOnly start, DateOnly end,
        ResearchExecutionSnapshot execution, IEnumerable<ResearchMetricsObservation> orderedObservations,
        IReadOnlyList<DateOnly>? eligibleValueDates = null)
    {
        ArgumentNullException.ThrowIfNull(orderedObservations);
        var metrics = new ResearchMetricsAccumulator(initialCapital, start, end, execution, eligibleValueDates);
        foreach (var observation in orderedObservations)
            switch (observation)
            {
                case ResearchFillObservation value: metrics.RecordFill(value.Fill); break;
                case ResearchMarkObservation value: metrics.ObserveMark(value.Mark.TimeNs, value.ValueDate, value.Mark.Contract, value.Mark.Price); break;
                case ResearchDayObservation value: metrics.CompleteDay(value.ValueDate, value.Complete, value.UnavailableReason); break;
                default: throw new ArgumentException("RESEARCH.UNKNOWN_METRIC_OBSERVATION", nameof(orderedObservations));
            }
        return new(metrics.CaptureMetrics(), metrics.CaptureTrades(), metrics.CaptureDailyEquity());
    }
}
