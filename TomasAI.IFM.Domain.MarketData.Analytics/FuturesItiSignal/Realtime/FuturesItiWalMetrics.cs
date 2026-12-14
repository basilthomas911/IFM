using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime;

/// <summary>Optional fixed-cardinality physical disk diagnostics, never a business clock or durability receipt.</summary>
internal static class FuturesItiWalMetrics
{
    internal const string MeterName = "TomasAI.IFM.Domain.MarketData.Analytics.ItiInputWal";
    static readonly Meter Meter = new(MeterName);
    static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("ifm.iti.wal.flush.duration", "ms");
    static readonly Counter<long> Flushes = Meter.CreateCounter<long>("ifm.iti.wal.flush");
    static long emissionFailures;
    internal static long EmissionFailures => Interlocked.Read(ref emissionFailures);
    static readonly ObservableCounter<long> ListenerFailures = Meter.CreateObservableCounter("ifm.iti.wal.metric.listener.failures", () => EmissionFailures);
    static readonly Counter<long> Reused = Meter.CreateCounter<long>("ifm.iti.wal.flush.reused");

    internal static void Flush(FileStream writer, string reason)
    {
        var started = Duration.Enabled ? Stopwatch.GetTimestamp() : 0;
        var outcome = "failed";
        try { writer.Flush(true); outcome = "completed"; }
        finally
        {
            try
            {
                if (Flushes.Enabled) Flushes.Add(1, new KeyValuePair<string, object?>("reason", reason), new KeyValuePair<string, object?>("outcome", outcome));
                if (started != 0) Duration.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    new KeyValuePair<string, object?>("reason", reason), new KeyValuePair<string, object?>("outcome", outcome));
            }
            catch (Exception) { Interlocked.Increment(ref emissionFailures); } // Diagnostics cannot change flush success or hide disk failure.
        }
    }
    internal static void RecordReusedFlush()
    {
        try { if (Reused.Enabled) Reused.Add(1, new KeyValuePair<string, object?>("reason", "ack")); }
        catch (Exception) { Interlocked.Increment(ref emissionFailures); }
    }
}
