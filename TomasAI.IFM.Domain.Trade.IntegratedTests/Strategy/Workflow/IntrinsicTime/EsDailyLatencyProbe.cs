using System.Diagnostics;
using System.Text.Json;
using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Domain.Trade.IntegratedTests.Strategy.Workflow.IntrinsicTime;

/// <summary>Opt-in test instrumentation. Records after the real ledger's durable Save completes.</summary>
sealed class EsDailyLatencyProbe : IDisposable
{
    readonly string label;
    readonly ActivityListener? listener;
    readonly MeterListener? meters;
    static readonly ActivitySource ProbeSource = new("TomasAI.IFM.EsDailyLatencyProbe");
    readonly ConcurrentDictionary<Activity,long> starts = new();
    readonly ConcurrentQueue<object> spans = new();
    readonly ConcurrentQueue<object> measurements = new();
    int collecting;
    int openingSaved;
    public EsDailyLatencyProbe(string label)
    {
        this.label = label;
        var fullTrace = Environment.GetEnvironmentVariable("IFM_ES_DAILY_LATENCY_TRACE") == "1";
        var boundaryOnly = Environment.GetEnvironmentVariable("IFM_ES_DAILY_LATENCY_BOUNDARIES") == "1";
        if (root is null || !fullTrace && !boundaryOnly) return;
        listener = new ActivityListener
        {
            ShouldListenTo = source => fullTrace
                ? source.Name.StartsWith("TomasAI.IFM.", StringComparison.Ordinal) || source.Name.StartsWith("Npgsql", StringComparison.Ordinal)
                : source.Name is "TomasAI.IFM.StrategyWorkflow" or "TomasAI.IFM.TradeBroker",
            Sample = (ref ActivityCreationOptions<ActivityContext> options) => fullTrace
                || options.Name is "risk.portfolio.evaluate" or "execution.authorized_dispatch" or "broker.emulator.place"
                    ? ActivitySamplingResult.AllDataAndRecorded : ActivitySamplingResult.None,
            ActivityStarted = activity => { if (Volatile.Read(ref collecting) != 0) starts[activity] = Stopwatch.GetTimestamp(); },
            ActivityStopped = activity =>
            {
                var stopped = Stopwatch.GetTimestamp();
                if (!starts.TryRemove(activity, out var started)) return;
                var tags = activity.TagObjects.Where(x => x.Key.StartsWith("ifm.", StringComparison.Ordinal)
                    || x.Key is "db.operation.name" or "db.query.summary" or "db.system.name")
                    .ToDictionary(x => x.Key, x => x.Value?.ToString());
                var sql = activity.GetTagItem("db.query.text")?.ToString() ?? activity.GetTagItem("db.statement")?.ToString();
                if (sql is not null)
                {
                    sql = System.Text.RegularExpressions.Regex.Replace(sql, "'(?:''|[^'])*'", "?");
                    sql = System.Text.RegularExpressions.Regex.Replace(sql, @"\b\d+\b", "#");
                    tags["sql.fingerprint"] = sql.Length > 400 ? sql[..400] : sql;
                }
                spans.Enqueue(new { Source = activity.Source.Name, Operation = activity.OperationName,
                    TraceId = activity.TraceId.ToString(), SpanId = activity.SpanId.ToString(), ParentSpanId = activity.ParentSpanId.ToString(),
                    Started = started, Stopped = stopped, Milliseconds = Stopwatch.GetElapsedTime(started, stopped).TotalMilliseconds, Tags = tags });
            }
        };
        ActivitySource.AddActivityListener(listener);
        if (!fullTrace) return;
        meters = new MeterListener
        {
            InstrumentPublished = (instrument, owner) =>
            {
                if (instrument.Name is "ifm.actor.stage.duration" or "ifm.actor.mailbox.queue_wait.duration"
                    or "ifm.actor.handler.duration" or "ifm.actor.mailbox.enqueue_wait.duration"
                    or "ifm.postgres.operation.duration" or "ifm.postgres.operation.completed") owner.EnableMeasurementEvents(instrument);
            }
        };
        meters.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
        {
            var at = Stopwatch.GetTimestamp(); var activity = Activity.Current;
            var labels = new Dictionary<string,string?>();
            foreach (var tag in tags) labels[tag.Key] = tag.Value?.ToString();
            measurements.Enqueue(new { Instrument = instrument.Name, Milliseconds = value, Observed = at,
                TraceId = activity?.TraceId.ToString(), SpanId = activity?.SpanId.ToString(),
                Actor = activity?.GetTagItem("ifm.actor.name")?.ToString(), Verb = activity?.GetTagItem("ifm.actor.verb")?.ToString(), Tags = labels });
        });
        meters.Start();
    }
    readonly Lock gate = new();
    readonly List<Input> inputs = [];
    readonly List<Order> orders = [];
    readonly HashSet<string> seen = new(StringComparer.Ordinal);
    readonly List<object> commits = [];
    readonly List<object> backlog = [];
    readonly TaskCompletionSource firstOpening = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly string? root = Environment.GetEnvironmentVariable("IFM_ES_DAILY_LATENCY_OUTPUT");
    sealed record ProcessStats(double GcPauseMs, long AllocatedBytes, int Gen0, int Gen1, int Gen2, double ProcessCpuMs)
    {
        public static ProcessStats Capture()
        {
            using var process = Process.GetCurrentProcess();
            return new(GC.GetTotalPauseDuration().TotalMilliseconds, GC.GetTotalAllocatedBytes(false),
                GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), process.TotalProcessorTime.TotalMilliseconds);
        }
    }
    sealed record Input(long Ordinal, long EventNs, long Received, ProcessStats Stats);
    sealed record Order(string Id, long Saved, ProcessStats Stats, double LedgerSaveMs);
    public void Received(long ordinal, long eventNs)
    {
        if (root is null) return;
        if (Volatile.Read(ref openingSaved) == 0) Volatile.Write(ref collecting, 1);
        lock (gate)
        {
            var received = Stopwatch.GetTimestamp();
            inputs.Add(new(ordinal, eventNs, received, ProcessStats.Capture()));
            if (Environment.GetEnvironmentVariable("IFM_ES_DAILY_LATENCY_PROFILE") == "1") EsDailyLatencyProfileEvents.Log.Input(ordinal, received);
        }
    }
    public IDisposable? Span(string operation) => listener is null ? null : ProbeSource.StartActivity("probe." + operation);
    public Task WaitForOpeningIfRequestedAsync(CancellationToken token)
        => root is not null && Environment.GetEnvironmentVariable("IFM_ES_DAILY_LATENCY_DEFER_FIXTURE") == "1"
            ? firstOpening.Task.WaitAsync(token) : Task.CompletedTask;
    public void Committed(long ordinal)
    { if (root is not null) lock (gate) commits.Add(new { Ordinal = ordinal, Observed = Stopwatch.GetTimestamp() }); }
    public void Backlog(long submitted, long committed, double elapsedMs)
    { if (root is not null) lock (gate) backlog.Add(new { Submitted = submitted, Committed = committed, Pending = Math.Max(0, submitted - committed), ElapsedMs = elapsedMs }); }
    public IEmulatorLedgerStore Wrap(FileEmulatorLedgerStore store) => root is null ? store : new Measured(store, this);
    void Saved(EmulatorLedgerCheckpoint checkpoint, long saveStarted, long savedAt)
    {
        lock (gate) foreach (var order in checkpoint.Orders)
            if (seen.Add(order.Request.BrokerOrderId))
            {
                orders.Add(new(order.Request.BrokerOrderId, savedAt, ProcessStats.Capture(), Stopwatch.GetElapsedTime(saveStarted, savedAt).TotalMilliseconds));
                if (Interlocked.Exchange(ref openingSaved, 1) == 0)
                {
                    Volatile.Write(ref collecting, 0);
                    if (Environment.GetEnvironmentVariable("IFM_ES_DAILY_LATENCY_PROFILE") == "1") EsDailyLatencyProfileEvents.Log.OpeningSaved(savedAt);
                }
                firstOpening.TrySetResult();
            }
    }
    public void Complete(long signalNs, long signalOrdinal)
    {
        if (root is null) return;
        lock (gate)
        {
            var source = inputs.Single(x => x.EventNs == signalNs);
            if (orders.Count < 2) throw new InvalidDataException("Both durable emulator orders are required.");
            if (orders[0].Saved < source.Received) throw new InvalidDataException("Order preceded its source input.");
            Directory.CreateDirectory(root);
            var result = new { Status = "Passed", Label = label, Boundary = "Native intake receipt to completed durable emulator opening-order Save; controlled execution fixture, not recorded-market burst",
                StopwatchFrequency = Stopwatch.Frequency, SignalOrdinal = signalOrdinal, SignalNs = signalNs,
                EventToOpeningOrderMilliseconds = Stopwatch.GetElapsedTime(source.Received, orders[0].Saved).TotalMilliseconds,
                FixturePreparationDeferred = Environment.GetEnvironmentVariable("IFM_ES_DAILY_LATENCY_DEFER_FIXTURE") == "1",
                Inputs = inputs, Commits = commits, Orders = orders, Backlog = backlog, Durability = "Unmodified Postgres actor commits, native input WAL and fsynced/atomic emulator ledger", LiveOrders = false };
            File.WriteAllText(Path.Combine(root, label + ".json"), JsonSerializer.Serialize(result));
            if (listener is not null) File.WriteAllText(Path.Combine(root, label + ".trace.json"), JsonSerializer.Serialize(spans.ToArray()));
            if (meters is not null) File.WriteAllText(Path.Combine(root, label + ".meters.json"), JsonSerializer.Serialize(measurements.ToArray()));
        }
    }
    public void Dispose()
    {
        meters?.Dispose(); listener?.Dispose();
        if (listener is not null && root is not null && !File.Exists(Path.Combine(root, label + ".trace.json")))
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, label + ".incomplete.trace.json"), JsonSerializer.Serialize(spans.ToArray()));
        }
    }
    sealed class Measured(FileEmulatorLedgerStore inner, EsDailyLatencyProbe probe) : IEmulatorLedgerStore, IEmulatorLedgerFileEvidence
    {
        public EmulatorLedgerCheckpoint? Load() => inner.Load();
        public void Save(EmulatorLedgerCheckpoint checkpoint)
        {
            var started = Stopwatch.GetTimestamp(); inner.Save(checkpoint); var stopped = Stopwatch.GetTimestamp();
            probe.Saved(checkpoint, started, stopped);
        }
        public string EffectivePath => inner.EffectivePath;
        public EmulatorOwnerCheckpointRequest FreezeCheckpointRequest(EmulatorOwnerCheckpointRequest proposed, bool exact) => inner.FreezeCheckpointRequest(proposed, exact);
        public EmulatorLedgerFileEvidence CaptureEvidence(EmulatorLedgerCheckpoint expected) => inner.CaptureEvidence(expected);
    }
}
