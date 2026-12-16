using System.Diagnostics.Metrics;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Replay;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

public sealed record ReplayMeterTiming(string Instrument, string Unit, string Tags, long Count, double Total,
    double Maximum);
public sealed record ReplayMeterTimingSnapshot(int Version, bool PhysicalDiagnosticsOnly, long DroppedMeasurements,
    ReplayMeterTiming[] Measurements);

/// <summary>Bounded observations of existing physical stage instruments. Never participates in replay admission or settlement.</summary>
public sealed class ReplayMeterTimings : IDisposable
{
    public const int MaximumSeries = 128;
    readonly object gate = new();
    readonly object stopGate = new();
    readonly Dictionary<(string Instrument, string Unit, string Tags), (long Count, double Total, double Maximum)> measurements = [];
    readonly MeterListener listener = new();
    long dropped;
    bool stopped;
    ReplayMeterTimingSnapshot? final;

    public ReplayMeterTimings()
    {
        listener.InstrumentPublished = (instrument, owner) =>
        {
            if ((instrument.Meter.Name == "TomasAI.IFM.Shared.EventModelActor"
                    && instrument.Name is "ifm.actor.stage.duration" or "ifm.actor.handler.duration" or "ifm.actor.mailbox.queue_wait.duration")
                || (instrument.Meter.Name == "TomasAI.IFM.Application.EventProjector" && instrument.Name is
                    "ifm.event_projector.stage.duration" or "ifm.event_projector.acquire.duration" or "ifm.event_projector.acquire.listener.failures")
                || (instrument.Meter.Name == "TomasAI.IFM.CommandAuditPersistence" && instrument.Name is
                    "ifm.command_audit.queue_wait.duration" or "ifm.command_audit.collection.duration" or "ifm.command_audit.sql.duration"
                    or "ifm.command_audit.commit.duration" or "ifm.command_audit.persist.duration" or "ifm.command_audit.batch.commands"
                    or "ifm.command_audit.listener.failures")
                || (instrument.Meter.Name == "TomasAI.IFM.Domain.MarketData.Analytics.ItiInputWal" && instrument.Name is
                    "ifm.iti.wal.flush.duration" or "ifm.iti.wal.flush" or "ifm.iti.wal.flush.reused" or "ifm.iti.wal.ack.duration"
                    or "ifm.iti.wal.metric.listener.failures")
                || (instrument.Meter.Name=="TomasAI.IFM.Storage.Postgres" && instrument.Name is
                    "ifm.postgres.operation.duration" or "ifm.postgres.operation.completed"))
                owner.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Observe(instrument, value, tags));
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Observe(instrument, value, tags));
        listener.Start();
    }

    void Observe(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        // Observer exceptions must never become business-handler failures.
        try
        {
            if (!double.IsFinite(value) || value < 0) { Interlocked.Increment(ref dropped); return; }
            var selected = new List<string>(4);
            foreach (var tag in tags)
                if (tag.Key is "actor.type" or "stage" or "projector" or "outcome" or "batch_mode" or "reason" or "operation")
                {
                    var text = tag.Value?.ToString() ?? "";
                    if (text.Length > 256) { Interlocked.Increment(ref dropped); return; }
                    selected.Add(tag.Key + "=" + text);
                }
            selected.Sort(StringComparer.Ordinal);
            var key = (instrument.Name, instrument.Unit ?? "", string.Join(';', selected));
            lock (gate)
            {
                if (stopped) return;
                if (!measurements.TryGetValue(key, out var prior) && measurements.Count == MaximumSeries)
                { Interlocked.Increment(ref dropped); return; }
                var total = prior.Total + value;
                if (!double.IsFinite(total)) { Interlocked.Increment(ref dropped); return; }
                measurements[key] = (checked(prior.Count + 1), total, Math.Max(prior.Maximum, value));
            }
        }
        catch { Interlocked.Increment(ref dropped); }
    }

    public ReplayMeterTimingSnapshot StopAndSnapshot()
    {
        lock (stopGate)
        {
            if (final is not null) return final;
            try { listener.RecordObservableInstruments(); }
            catch { Interlocked.Increment(ref dropped); }
            lock (gate) stopped = true;
            listener.Dispose();
            lock (gate)
                return final = new(1, true, Interlocked.Read(ref dropped), measurements
                    .OrderBy(pair => pair.Key.Instrument, StringComparer.Ordinal).ThenBy(pair => pair.Key.Tags, StringComparer.Ordinal)
                    .Select(pair => new ReplayMeterTiming(pair.Key.Instrument, pair.Key.Unit, pair.Key.Tags, pair.Value.Count,
                        pair.Value.Total, pair.Value.Maximum)).ToArray());
        }
    }
    public void Dispose() => StopAndSnapshot();
}

public sealed record ReplayMeterTimingEvidence(string Availability, string? Path, string? Sha256, string? ErrorType);

internal static class ReplayMeterTimingEvidenceWriter
{
    /// <summary>Optional physical evidence cannot replace a business failure or prevent observer shutdown.</summary>
    internal static async Task<ReplayMeterTimingEvidence> CaptureAsync(ReplayMeterTimings meter,
        string directory, ReplayStageTimingScope scope, CancellationToken token)
    {
        try
        {
            var snapshot = meter.StopAndSnapshot();
            var path = System.IO.Path.Combine(directory, "replay-owner-meter-timings.json");
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { Scope = scope, ExcludesStartupAndWarmup = true,
                ListenerFailureCountersAreProcessLifetime = true, MeasurementsAreOverlappingNotAdditive = true, Timings = snapshot });
            await ReplayWorkerRun.WriteAtomicAsync(path, bytes, token).ConfigureAwait(false);
            return new("Ready", path, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), null);
        }
        catch (Exception error) { return new("Unavailable", null, null, error.GetType().FullName); }
        finally { meter.Dispose(); }
    }
}
