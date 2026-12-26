using System.Diagnostics;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Application.Backtesting.Control;

namespace TomasAI.IFM.Application.Backtesting.RunHost.Charts;

/// <summary>Physical-time observer. Its only input is committed read projections;
/// replay never awaits this loop or includes it in causal acknowledgements.
/// Immutable bounded disk pages retain history while memory retains page indexes.</summary>
public sealed class BacktestingChartPublisher(Guid runId, long generation, Guid workerGeneration,
    Func<IReadOnlyList<BacktestingChartReadContext>> capture, IBacktestingChartProjectionReader reader,
    string archiveDirectory)
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    readonly SemaphoreSlim reading = new(1, 1);
    readonly object sync = new();
    readonly Dictionary<DateOnly, Day> days = [];
    readonly string root = RequireRoot(archiveDirectory);
    Guid archiveEpoch = Guid.NewGuid();
    long attempts, revision, failures, sourceRows, points, allocations;
    double lastReadMs;
    int active;
    bool completed;
    long polls;
    AttemptSupervisor? supervision;ObserverReadGate? observation;
    public void BindSupervision(AttemptSupervisor owner)
    {
        if(owner.Identity.RunId!=runId||owner.Identity.Generation!=generation)throw new SupervisionException("SUPERVISION.CHART_ATTEMPT_IDENTITY");
        if(Interlocked.CompareExchange(ref supervision,owner,null) is{} previous&&!ReferenceEquals(previous,owner))throw new SupervisionException("SUPERVISION.CHART_ALREADY_BOUND");
        observation??=new ObserverReadGate(owner,owner.PhysicalTime);
    }
    public bool SupervisionBound=>supervision is not null;
    public byte[] SerializeResponse(BacktestingChartEnvelope envelope)
    {
        var owner=supervision??throw new SupervisionException("SUPERVISION.CHART_NOT_BOUND");
        var allSeries=envelope.Charts.Values.SelectMany(c=>c.Series).ToArray();var totalPoints=allSeries.Sum(s=>s.Points.Length);
        var plot=W10BoundedJson.Serialize(envelope.Charts,owner.Profile.Chart.PlotBytes,owner,"SUPERVISION.CHART_PLOT_BYTES");
        var metadata=W10BoundedJson.Serialize(envelope with{Charts=new Dictionary<string,BacktestingChartSnapshot>()},owner.Profile.Chart.MetadataBytes,owner,"SUPERVISION.CHART_METADATA_BYTES");
        observation!.RequirePlots(envelope.Charts.Count,allSeries.Length,allSeries.Length==0?0:allSeries.Max(s=>s.Points.Length),totalPoints,plot.Length,metadata.Length);
        var bytes=W10BoundedJson.Serialize(envelope,owner.Profile.ResponseBytes,owner,"SUPERVISION.CHART_RESPONSE_BYTES");observation.RequirePage(totalPoints,bytes.Length,totalPoints);return bytes;
    }

    string? lastFailure;
    sealed class Day(BacktestingChartReadContext context)
    {
        internal BacktestingChartReadContext Context = context;
        internal CommittedMarketChartCursor? Cursor;
        internal string? AdditionalProgress;
        internal readonly List<Chunk> Chunks = [];
        internal long Count;
        internal object? Outlook, Financial, BollingerHistory;
        internal object[] Calendar = [];
        internal Dictionary<string, string> Missing = [];
    }
    sealed record Chunk(long Start, int Count, string Path);
    sealed record Cursor(Guid RunId, long Generation, Guid Epoch, DateOnly Date, long Offset);

    public BacktestingChartMetrics Metrics => new(Interlocked.Read(ref attempts), Interlocked.Read(ref revision),
        Interlocked.Read(ref failures), Interlocked.Read(ref sourceRows), Interlocked.Read(ref points),
        Volatile.Read(ref lastReadMs), Interlocked.Read(ref allocations), Volatile.Read(ref active) != 0, Volatile.Read(ref lastFailure));

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
        do
        {
            try { await PollOnceAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (Exception error) { Interlocked.Increment(ref failures); Volatile.Write(ref lastFailure, "BACKTEST.CHARTS.READ_FAILED." + error.GetType().Name); }
            // Skip missed ticks. A slow read never produces a catch-up burst.
            await Task.Delay(TimeSpan.FromMilliseconds(supervision?.Profile.Chart.PollMilliseconds??1000), supervision?.PhysicalTime??TimeProvider.System, cancellationToken).ConfigureAwait(false);
        } while (!cancellationToken.IsCancellationRequested);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    /// <summary>Single flight: a slow observer read cannot accumulate timers,
    /// connections or a work queue. It never delays a concurrent replay frame.</summary>
    public async Task<bool> PollOnceAsync(CancellationToken cancellationToken)
    {
        if (!await reading.WaitAsync(0, cancellationToken).ConfigureAwait(false)) return false;
        try
        {
            if (completed) return false;
            using var observationLease=observation?.TryBeginRead();if(supervision is not null&&observationLease is null)return false;
            var contexts = Capture();
            if (contexts.Length != 0)
            {
                var poll = Interlocked.Increment(ref polls);
                // Bound each physical tick to one source page. Prior sessions
                // receive every fourth turn; terminal rescan independently drains all.
                var selected = contexts.Length == 1 || poll % 4 != 0 ? contexts[^1]
                    : contexts[(int)((poll / 4 - 1) % (contexts.Length - 1))];
                await ReadPageAsync(selected, cancellationToken).ConfigureAwait(false);
            }
            return true;
        }
        finally { reading.Release(); }
    }

    BacktestingChartReadContext[] Capture()
    {
        var contexts = capture().ToArray();
        if (contexts.Length > 2048 || contexts.GroupBy(value => value.ValueDate).Any(group => group.Count() != 1))
            throw new InvalidDataException("BACKTEST.CHARTS.SESSION_BOUND");
        foreach (var context in contexts)
            if (context.RunId != runId || context.Generation != generation || context.WorkerGeneration != workerGeneration
                || context.SessionEpoch == Guid.Empty || context.LogicalUtc.Offset != TimeSpan.Zero
                || context.Contract is not { Length: 10 } || !context.Contract.StartsWith("ES", StringComparison.Ordinal))
                throw new InvalidDataException("BACKTEST.CHARTS.GENERATION_FENCED");
        return contexts.OrderBy(value => value.ValueDate).ToArray();
    }

    async Task<bool> ReadPageAsync(BacktestingChartReadContext context, CancellationToken cancellationToken)
    {
        Day day;
        lock (sync)
        {
            if (!days.TryGetValue(context.ValueDate, out day!)) days.Add(context.ValueDate, day = new(context));
            if (day.Context.SessionEpoch != context.SessionEpoch || day.Context.Contract != context.Contract)
                throw new InvalidDataException("BACKTEST.CHARTS.SESSION_FENCED");
        }
        Interlocked.Increment(ref attempts); Interlocked.Exchange(ref active, 1);
        var watch = Stopwatch.StartNew(); var before = GC.GetTotalAllocatedBytes(false);
        try
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            budget.CancelAfter(TimeSpan.FromSeconds(2));
            var batch = await reader.ReadAsync(context, day.Cursor, Math.Min(2048,supervision?.Profile.PageItems??2048), budget.Token).ConfigureAwait(false);
            if (batch.Points.Length > 2048 * 8 || batch.Points.Any(value => value.SourceUtc > context.LogicalUtc
                || value.SourceUtc.Offset != TimeSpan.Zero || !double.IsFinite(value.Value)
                || value.Identity.Length > 1024 || value.Series.Length > 512 || value.Chart.Length > 64))
                throw new InvalidDataException("BACKTEST.CHARTS.PROJECTION_BOUND");
            if (batch.HasMore && (batch.NextCursor is null || batch.NextCursor == day.Cursor))
                throw new InvalidDataException("BACKTEST.CHARTS.CURSOR_DID_NOT_ADVANCE");
            if (batch.AdditionalHistoryHasMore && (string.IsNullOrEmpty(batch.AdditionalProgressIdentity) || batch.AdditionalProgressIdentity == day.AdditionalProgress))
                throw new InvalidDataException("BACKTEST.CHARTS.ADDITIONAL_CURSOR_DID_NOT_ADVANCE");
            var chunkPath = Path.Combine(root, archiveEpoch.ToString("N"), context.ValueDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
                day.Chunks.Count.ToString("D8", CultureInfo.InvariantCulture) + ".json");
            if (batch.Points.Length != 0)
            {
                TomasAI.IFM.Application.Backtesting.CaseAccess.NormalDirectoryEffects.CreateDirectory(Path.GetDirectoryName(chunkPath)!);
                var temporary=chunkPath+"."+Guid.NewGuid().ToString("N")+".tmp";
                try
                {
                    await using(var file = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.Read,
                        65536, FileOptions.Asynchronous))
                    {
                        await JsonSerializer.SerializeAsync(file, batch.Points, Json, cancellationToken).ConfigureAwait(false);
                        await file.FlushAsync(cancellationToken).ConfigureAwait(false);
                    }
                    TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.Move(temporary,chunkPath,false);
                }
                finally{if(TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.Exists(temporary))TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.Delete(temporary);}
            }
            lock (sync)
            {
                if (batch.Points.Length != 0) { day.Chunks.Add(new(day.Count, batch.Points.Length, chunkPath)); day.Count += batch.Points.Length; }
                day.Cursor = batch.NextCursor; day.Context = context; day.Outlook = batch.Outlook; day.Financial = batch.Financial;day.BollingerHistory=batch.BollingerHistory;
                day.AdditionalProgress = batch.AdditionalProgressIdentity;
                day.Calendar = batch.Calendar ?? []; day.Missing = new(batch.NoCoverage ?? new Dictionary<string, string>(), StringComparer.Ordinal);
                Interlocked.Add(ref points, batch.Points.Length); Interlocked.Increment(ref revision);
                Interlocked.Add(ref sourceRows, batch.SourceRows);
                Volatile.Write(ref lastFailure, null);
            }
            reader.ConfirmPublished(batch);
            return batch.HasMore || batch.AdditionalHistoryHasMore;
        }
        finally
        {
            Volatile.Write(ref lastReadMs, watch.Elapsed.TotalMilliseconds);
            Interlocked.Add(ref allocations, Math.Max(0, GC.GetTotalAllocatedBytes(false) - before));
            Interlocked.Exchange(ref active, 0);
        }
    }

    /// <summary>Reads immutable cache pages, never the application database.
    /// Display pagination is independent of the complete retained disk history.</summary>
    public async Task<BacktestingChartEnvelope?> GetAsync(DateOnly? valueDate = null, string? after = null,
        int limit = 2048, CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 2048) throw new ArgumentException("Chart page limit must be 1–2048.");
        if(supervision is{} bounded){limit=Math.Min(limit,Math.Min(bounded.Profile.PageItems,bounded.Profile.Chart.PagePoints));}
        Chunk[] chunks; Day day; DateOnly[] dates; long offset = 0, count, currentRevision; bool terminal; Guid epoch;
        lock (sync)
        {
            dates = days.Keys.Order().ToArray(); if (dates.Length == 0) return null;
            var date = valueDate ?? dates[^1]; if (!days.TryGetValue(date, out day!)) return null;
            epoch = archiveEpoch;
            if (after is not null)
            {
                var cursor = BacktestingChartHistoryCursor.Decode(after);
                if (cursor.RunId != runId || cursor.Generation != generation || cursor.Epoch != epoch || cursor.Date != date
                    || cursor.Offset < 0 || cursor.Offset > day.Count) throw new ArgumentException("Chart cursor is fenced.");
                offset = cursor.Offset;
            }
            chunks = day.Chunks.Where(value => value.Start + value.Count > offset).ToArray();
            count = day.Count; currentRevision = revision; terminal = completed;
        }
        List<BacktestingChartPoint> selected = [];
        foreach (var chunk in chunks)
        {
            if (selected.Count >= limit) break;
            await using var file = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(chunk.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous);
            if (file.Length > 16 * 1024 * 1024) throw new InvalidDataException("BACKTEST.CHARTS.CACHE_PAGE_BOUND");
            var rows = await JsonSerializer.DeserializeAsync<BacktestingChartPoint[]>(file, Json, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("BACKTEST.CHARTS.CACHE_PAGE_INVALID");
            if (rows.Length != chunk.Count) throw new InvalidDataException("BACKTEST.CHARTS.CACHE_PAGE_CHANGED");
            selected.AddRange(rows.Skip((int)Math.Max(0, offset - chunk.Start)).Take(limit - selected.Count));
        }
        var end = offset + selected.Count;
        var charts = selected.GroupBy(value => value.Chart).ToDictionary(group => group.Key, group =>
        {
            var values = group.ToArray(); return new BacktestingChartSnapshot("Committed projection history", Seconds(values.Min(value => value.SourceUtc)),
                Seconds(values.Max(value => value.SourceUtc)), values.Min(value => value.Value), values.Max(value => value.Value),
                values.GroupBy(value => (value.Series, value.Color)).Select(series => new BacktestingChartSeries(series.Key.Series, series.Key.Color,
                    series.OrderBy(value => value.SourceUtc).Select(value => new[] { Seconds(value.SourceUtc), value.Value }).ToArray())).ToArray());
        }, StringComparer.Ordinal);
        var missing = new Dictionary<string, string>(day.Missing, StringComparer.Ordinal);
        if (Volatile.Read(ref lastFailure) is { } failed) missing["observerRead"] = failed;
        if (!terminal) missing["historyCompleteness"] = "Active incremental observation; terminal drained-store rescan is pending.";
        var envelope=new BacktestingChartEnvelope(runId, generation, workerGeneration, currentRevision, day.Context.LogicalUtc, day.Context.SessionEpoch,
            day.Context.ValueDate, dates, charts, day.Financial, day.Calendar, day.Outlook, missing,
            new(Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new Cursor(runId, generation, epoch, day.Context.ValueDate, end), Json)),
                end < count, terminal ? day.Context.LogicalUtc : null, terminal,
                "Independent committed read projections; no cross-store atomic snapshot is asserted."), Metrics,day.BollingerHistory);
        if(supervision is not null)_=SerializeResponse(envelope);return envelope;
    }

    /// <summary>Call only after business writers physically join. Rebuilds from
    /// the drained committed stores so delayed projection commits cannot leave
    /// holes behind an earlier observer cursor. No replay acknowledgement waits here.</summary>
    public async Task<BacktestingChartArchive> CompleteAndArchiveAsync(CancellationToken cancellationToken)
    {
        await reading.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (completed) throw new InvalidOperationException("Chart archive already completed.");
            var contexts = Capture();
            reader.Reset();
            lock (sync) { days.Clear(); archiveEpoch = Guid.NewGuid(); points = 0; }
            foreach (var context in contexts)
                while(true)
                {
                    using var observerLease=await WaitForTerminalReadAsync(cancellationToken).ConfigureAwait(false);
                    if(!await ReadPageAsync(context,cancellationToken).ConfigureAwait(false))break;
                }
            lock (sync) completed = true;
            var path = Path.Combine(root, "charts-" + archiveEpoch.ToString("N") + ".zip");
            await using (var file = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536, FileOptions.Asynchronous))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true))
            {
                var manifest = zip.CreateEntry("manifest.json"); await using (var output = manifest.Open())
                    await JsonSerializer.SerializeAsync(output, new { Version = 1, RunId = runId, Generation = generation, WorkerGeneration = workerGeneration,
                        Revision = revision, PointCount = points, Complete = true, Sessions = contexts, Metrics, Epoch = archiveEpoch }, Json, cancellationToken).ConfigureAwait(false);
                foreach (var day in days.OrderBy(value => value.Key))
                {
                    var metadata = zip.CreateEntry(day.Key.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "/snapshot.json");
                    await using (var output = metadata.Open()) await JsonSerializer.SerializeAsync(output,
                        await GetAsync(day.Key, cancellationToken: cancellationToken).ConfigureAwait(false), Json, cancellationToken).ConfigureAwait(false);
                    var index = zip.CreateEntry(day.Key.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "/index.json");
                    await using (var output = index.Open()) await JsonSerializer.SerializeAsync(output,
                        day.Value.Chunks.Select(chunk => new { chunk.Start, chunk.Count, File = Path.GetFileName(chunk.Path) }), Json, cancellationToken).ConfigureAwait(false);
                    foreach (var chunk in day.Value.Chunks)
                    {
                        var entry = zip.CreateEntry(day.Key.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "/" + Path.GetFileName(chunk.Path));
                        await using var output = entry.Open(); await using var input = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenRead(chunk.Path);
                        await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
                    }
                }
            }
            await using var archive = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenRead(path);
            var sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(archive, cancellationToken).ConfigureAwait(false));
            return new(path, archive.Length, sha, points, revision);
        }
        finally { reading.Release(); }
    }
    async Task<IDisposable?> WaitForTerminalReadAsync(CancellationToken token)
    {
        if(observation is null)return null;
        while(true)
        {
            token.ThrowIfCancellationRequested();var lease=observation.TryBeginRead();if(lease is not null)return lease;
            await Task.Delay(TimeSpan.FromMilliseconds(supervision!.Profile.Chart.PollMilliseconds),supervision.PhysicalTime,token).ConfigureAwait(false);
        }
    }
    static double Seconds(DateTimeOffset value) => value.ToUnixTimeMilliseconds() / 1000d;
    static string RequireRoot(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith("\\\\", StringComparison.Ordinal))
            throw new ArgumentException("A run-owned absolute local chart cache directory is required.");
        return Path.GetFullPath(path);
    }
}
