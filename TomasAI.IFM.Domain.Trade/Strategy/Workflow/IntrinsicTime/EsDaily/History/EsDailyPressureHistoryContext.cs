using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;

/// <summary>Only five prior eligible sessions are needed for runtime H2; full history remains at its immutable numeric source fence.</summary>
public static class EsDailyPressureHistoryContext
{
    public static EsDailyHistoryDefinition Select(EsDailyHistoryDefinition source, IReadOnlyCollection<DateOnly> prior)
    {
        var dates = prior.ToHashSet();
        return source with { Sessions = source.Sessions.Where(session => dates.Contains(session.Date))
            .Select(session => session with { MorningRows = [] }).ToArray(), Calibrations = [], Operations = [] };
    }
}
