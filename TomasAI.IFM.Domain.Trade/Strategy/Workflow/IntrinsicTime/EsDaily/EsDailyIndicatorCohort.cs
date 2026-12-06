using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>The latest completed five-minute cohort must already be published at the source observation.</summary>
public static class EsDailyIndicatorCohort
{
    const long FiveMinutesNs = 300_000_000_000;
    public static bool IsCurrent(EsDailySourceFrame frame, bool allowPublicationDelay = false) => frame.EventNs > 0 && frame.Indicators is { } indicators
        && indicators.BarEndNs > 0 && indicators.BarEndNs <= frame.EventNs / FiveMinutesNs * FiveMinutesNs
        && indicators.BarEndNs >= (frame.EventNs - (allowPublicationDelay ? 1_000_000_000 : 0)) / FiveMinutesNs * FiveMinutesNs
        && indicators.PublishedNs >= indicators.BarEndNs && indicators.PublishedNs <= frame.EventNs;
}
