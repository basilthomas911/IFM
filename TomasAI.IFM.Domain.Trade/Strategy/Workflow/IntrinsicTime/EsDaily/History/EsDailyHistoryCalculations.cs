using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;

public sealed record EsDailyFailureContext(bool Qualified, int PriorSessions, int Resolved, int Failed,
    double? Severity, Guid[] CompletionEvents, long MaximumSourceNs);

/// <summary>Reads only a supplied committed state/fence. A missing expected session is never cold-start fallback.</summary>
public static class EsDailyHistoryCalculations
{
    public static EsDailyFailureContext FailureContext(EsDailyHistoryDefinition state, DateOnly date,
        IReadOnlyList<DateOnly> expectedPriorEligibleSessions, EsDailyHistoryClock clock, int direction)
    {
        ArgumentNullException.ThrowIfNull(state); ArgumentNullException.ThrowIfNull(expectedPriorEligibleSessions);
        if (!Enum.IsDefined(clock) || direction is not (-1 or 1) || expectedPriorEligibleSessions.Count > 5
            || expectedPriorEligibleSessions.Any(d => d >= date)
            || !expectedPriorEligibleSessions.SequenceEqual(expectedPriorEligibleSessions.Distinct().Order()))
            throw new ArgumentException("ES_DAILY.HISTORY_CONTEXT_FENCE_INVALID");
        var sessions = expectedPriorEligibleSessions.Select(d => state.Sessions.SingleOrDefault(s => s.Date == d && s.Eligible)
            ?? throw new InvalidOperationException("ES_DAILY.HISTORY_EXPECTED_SESSION_MISSING")).ToArray();
        var waves = sessions.SelectMany(s => s.Waves).Where(w => w.Clock == clock && w.Direction == direction && w.Resolved).ToArray();
        var failed = waves.Count(w => !w.ReachedExtension);
        return new(sessions.Length == 5 && waves.Length > 0, sessions.Length, waves.Length, failed,
            waves.Length == 0 ? null : (double)failed / waves.Length, sessions.Select(s => s.CompletionEventId).ToArray(),
            sessions.Select(s => s.CompletedThroughNs).DefaultIfEmpty().Max());
    }

    public static EsDailyGuardCutoffs Guard(EsDailyHistoryDefinition state, DateOnly forecastMonth,
        IReadOnlyList<DateOnly> expectedSessions)
    {
        ArgumentNullException.ThrowIfNull(state); ArgumentNullException.ThrowIfNull(expectedSessions);
        if (forecastMonth.Year < 1971 || forecastMonth.Day != 1 || expectedSessions.Count == 0
            || !expectedSessions.SequenceEqual(expectedSessions.Distinct().Order()))
            throw new ArgumentException("ES_DAILY.GUARD_HISTORY_FENCE_INVALID");
        var start = forecastMonth.AddMonths(-6);
        var sessions = expectedSessions.Select(date => state.Sessions.SingleOrDefault(s => s.Date == date)
            ?? throw new InvalidOperationException("ES_DAILY.HISTORY_EXPECTED_SESSION_MISSING")).ToArray();
        if (sessions.Any(s => s.Date < start || s.Date >= forecastMonth))
            throw new ArgumentException("ES_DAILY.GUARD_FUTURE_OR_OUTSIDE_HISTORY");
        var rows = sessions.Where(s => s.Eligible).SelectMany(s => s.MorningRows).ToArray();
        return new(EsDailyCalculations.LinearQuantile(rows.Select(r => r.AtrRatio), .4),
            EsDailyCalculations.LinearQuantile(rows.Select(r => r.ReversalEfficiency), .4),
            EsDailyCalculations.LinearQuantile(rows.Select(r => r.VwapDistanceT), .8),
            EsDailyCalculations.LinearQuantile(rows.Select(r => r.RthReturnT), .8),
            EsDailyCalculations.LinearQuantile(rows.Where(r => r.First15DownsideT.HasValue).Select(r => r.First15DownsideT!.Value), .6));
    }
}
