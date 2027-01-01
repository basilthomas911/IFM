namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
/// <summary>Immutable original-ordinal completed-second measurements. No history/eligibility/Accepted decision.</summary>
public sealed record EsDailyPressureWindowFacts(long SignalNs,long FirstSourceEndNs,long MaximumSourceNs,
 int RecentCount,double RecentVolume,double BaselineVolume,double RecentGapVolume,double Variation,
 double PrecedingClose,double? LastClose,double BaselineCoverageSeconds);
