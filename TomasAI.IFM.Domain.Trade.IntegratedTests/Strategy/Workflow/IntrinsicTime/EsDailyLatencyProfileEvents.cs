using System.Diagnostics.Tracing;

namespace TomasAI.IFM.Domain.Trade.IntegratedTests.Strategy.Workflow.IntrinsicTime;

[EventSource(Name = "IFM-EsDaily-Latency")]
sealed class EsDailyLatencyProfileEvents : EventSource
{
    public static readonly EsDailyLatencyProfileEvents Log = new();
    [Event(1)] public void Input(long ordinal, long stopwatch) => WriteEvent(1, ordinal, stopwatch);
    [Event(2)] public void OpeningSaved(long stopwatch) => WriteEvent(2, stopwatch);
}
