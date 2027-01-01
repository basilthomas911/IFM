using System.IO.Compression;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.RunHost.Charts;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class BacktestingChartPublisherTests
{
    sealed class CancelFirstChunk(CancellationTokenSource stop):IBacktestingChartProjectionReader
    {
        readonly Reader inner=new(1);int calls;
        public async Task<BacktestingChartProjectionBatch> ReadAsync(BacktestingChartReadContext context,CommittedMarketChartCursor? after,int limit,CancellationToken token)
        {var batch=await inner.ReadAsync(context,after,limit,token);if(++calls==1)stop.Cancel();return batch;}
    }
    [Fact]
    public async Task Interrupted_chunk_write_leaves_no_partial_final_file_and_can_retry_the_same_page()
    {
        using var fixture=new Fixture();using var stop=new CancellationTokenSource();var publisher=fixture.Create(new CancelFirstChunk(stop));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>publisher.PollOnceAsync(stop.Token));
        Assert.Empty(Directory.EnumerateFiles(fixture.Root,"*.json",SearchOption.AllDirectories));
        Assert.Empty(Directory.EnumerateFiles(fixture.Root,"*.tmp",SearchOption.AllDirectories));
        Assert.Equal(0,publisher.Metrics.HistoryPointCount);
        Assert.True(await publisher.PollOnceAsync(default));var snapshot=await publisher.GetAsync();Assert.NotNull(snapshot);
        Assert.Single(snapshot.Charts["price"].Series.Single().Points);Assert.Equal(1,publisher.Metrics.HistoryPointCount);
    }
    static readonly DateTimeOffset Start = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);
    sealed class Fixture : IDisposable
    {
        internal readonly string Root = Path.Combine(Path.GetTempPath(), "ifm-chart-observer-" + Guid.NewGuid().ToString("N"));
        internal BacktestingChartReadContext Context = new(Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(), "ES20261218", new(2026, 11, 4), Start.AddDays(1));
        internal BacktestingChartPublisher Create(IBacktestingChartProjectionReader reader) => new(Context.RunId, Context.Generation,
            Context.WorkerGeneration, () => [Context], reader, Root);
        public void Dispose() { if (Directory.Exists(Root)) Directory.Delete(Root, true); }
    }
    sealed class Reader(int count) : IBacktestingChartProjectionReader
    {
        internal int Calls;
        public Task<BacktestingChartProjectionBatch> ReadAsync(BacktestingChartReadContext context, CommittedMarketChartCursor? after, int limit, CancellationToken token)
        {
            Calls++;
            var offset = after is null ? 0 : int.Parse(after.Identity, System.Globalization.CultureInfo.InvariantCulture);
            var size = Math.Min(count - offset, limit);
            var rows = Enumerable.Range(offset + 1, size).Select(index => new BacktestingChartPoint(index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "price", "ES", "#61afef", Start.AddSeconds(index), 6000 + index)).ToArray();
            return Task.FromResult(new BacktestingChartProjectionBatch(size == 0 ? after : new(rows[^1].SourceUtc, "price", (offset + size).ToString(System.Globalization.CultureInfo.InvariantCulture)),
                offset + size < count, rows, SourceRows: size));
        }
    }

    [Fact]
    public async Task FullHistoryBeyondEightThousandPointsRemainsPagedAndTerminalArchiveIsComplete()
    {
        using var f = new Fixture(); var reader = new Reader(9001); var publisher = f.Create(reader);
        Assert.True(await publisher.PollOnceAsync(default));
        var active = await publisher.GetAsync(); Assert.NotNull(active); Assert.False(active.History.Complete);
        var retiredCursor = active.History.NextCursor;
        var archive = await publisher.CompleteAndArchiveAsync(default);
        Assert.Equal(9001, archive.PointCount); Assert.Equal(64, archive.Sha256.Length);
        long points = 0; string? cursor = null;
        do
        {
            var page = await publisher.GetAsync(after: cursor, limit: 1000);
            Assert.NotNull(page); Assert.True(page.History.Complete);
            var count = page.Charts.Values.SelectMany(chart => chart.Series).Sum(series => series.Points.Length);
            Assert.InRange(count, 0, 1000); points += count; cursor = page.History.NextCursor;
            if (!page.History.HasMore) break;
        } while (true);
        Assert.Equal(9001, points);
        await Assert.ThrowsAsync<ArgumentException>(() => publisher.GetAsync(after: retiredCursor));
        var calls = reader.Calls; await publisher.GetAsync(); Assert.Equal(calls, reader.Calls); // HTTP/cache reads cannot trigger projection reads.
        using var zip = ZipFile.OpenRead(archive.Path);
        using var metadata = JsonDocument.Parse(await new StreamReader(zip.GetEntry("manifest.json")!.Open()).ReadToEndAsync());
        Assert.True(metadata.RootElement.GetProperty("complete").GetBoolean());
        Assert.Equal(9001, metadata.RootElement.GetProperty("pointCount").GetInt64());
        Assert.Equal(5, zip.Entries.Count(entry => entry.Name is not ("snapshot.json" or "index.json") && entry.FullName.StartsWith("20261104/", StringComparison.Ordinal)));
    }

    sealed class Blocked : IBacktestingChartProjectionReader
    {
        internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<BacktestingChartProjectionBatch> ReadAsync(BacktestingChartReadContext context, CommittedMarketChartCursor? after, int limit, CancellationToken token)
        { Entered.SetResult(); await Release.Task.WaitAsync(token); return new(null, false, []); }
    }

    [Fact]
    public async Task SlowReadCannotQueuePollsOrPreventIndependentCachedReads()
    {
        using var f = new Fixture(); var reader = new Blocked(); var publisher = f.Create(reader);
        var reading = publisher.PollOnceAsync(default); await reader.Entered.Task.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.False(await publisher.PollOnceAsync(default));
        var cached = await publisher.GetAsync().WaitAsync(TimeSpan.FromSeconds(1));
        Assert.NotNull(cached); Assert.Empty(cached.Charts); Assert.True(cached.Metrics.Reading);
        reader.Release.SetResult(); Assert.True(await reading);
        Assert.False(publisher.Metrics.Reading);
    }

    [Fact]
    public async Task ForeignSessionIdentityIsRejectedBeforeAnyRead()
    {
        using var f = new Fixture(); var reader = new Reader(1); var publisher = f.Create(reader);
        f.Context = f.Context with { Generation = 2 };
        await Assert.ThrowsAsync<InvalidDataException>(() => publisher.PollOnceAsync(default));
        Assert.Equal(0, reader.Calls);
    }

    [Fact]
    public async Task FutureSourceCannotBecomeAChartPoint()
    {
        using var f = new Fixture(); var publisher = f.Create(new Reader(1));
        f.Context = f.Context with { LogicalUtc = Start };
        await Assert.ThrowsAsync<InvalidDataException>(() => publisher.PollOnceAsync(default));
        Assert.Equal(0, publisher.Metrics.HistoryPointCount);
    }

    [Fact]
    public async Task RetainedTerminalHistorySurvivesDeletionOfAllMutableRunFiles()
    {
        using var f = new Fixture(); var publisher = f.Create(new Reader(9001));
        var archive = await publisher.CompleteAndArchiveAsync(default);
        var run = new BacktestingRun { Id = new(f.Context.RunId), Generation = 1,
            RequestSha256 = new('a', 64), TargetRegistrySha256 = new('b', 64) };
        var retained = f.Root + "-control";
        try
        {
            await BacktestingRetainedCharts.RetainAsync(run, f.Root, retained,
                new(archive.Path, archive.Bytes, archive.Sha256, archive.PointCount, archive.Revision), default);
            Directory.Delete(f.Root, true);
            await Assert.ThrowsAsync<ArgumentException>(() => BacktestingRetainedCharts.ReadAsync(run, retained, null,
                Convert.ToBase64String("{}"u8.ToArray()), 1000, default));
            string? cursor = null; long count = 0;
            do
            {
                var page = await BacktestingRetainedCharts.ReadAsync(run, retained, null, cursor, 1000, default);
                Assert.NotNull(page);
                Assert.Equal(run.Id.Value, page.Value.GetProperty("runId").GetGuid());
                foreach (var chart in page.Value.GetProperty("charts").EnumerateObject())
                    foreach (var series in chart.Value.GetProperty("series").EnumerateArray()) count += series.GetProperty("points").GetArrayLength();
                var history = page.Value.GetProperty("history"); Assert.True(history.GetProperty("complete").GetBoolean());
                cursor = history.GetProperty("nextCursor").GetString();
                if (!history.GetProperty("hasMore").GetBoolean()) break;
            } while (true);
            Assert.Equal(9001, count);
        }
        finally { if (Directory.Exists(retained)) Directory.Delete(retained, true); }
    }

    sealed class Slow : IBacktestingChartProjectionReader
    {
        internal readonly List<long> Starts = [];
        internal readonly TaskCompletionSource Second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<BacktestingChartProjectionBatch> ReadAsync(BacktestingChartReadContext context, CommittedMarketChartCursor? after, int limit, CancellationToken token)
        {
            Starts.Add(System.Diagnostics.Stopwatch.GetTimestamp());
            if (Starts.Count == 2) Second.TrySetResult();
            await Task.Delay(TimeSpan.FromMilliseconds(1300), token);
            return new(null, false, []);
        }
    }
    [Fact]
    public async Task SlowPhysicalReadsSkipMissedTicksInsteadOfProducingCatchupBursts()
    {
        using var f = new Fixture(); var source = new Slow(); var publisher = f.Create(source);
        using var stop = new CancellationTokenSource(); var running = publisher.RunAsync(stop.Token);
        await source.Second.Task.WaitAsync(TimeSpan.FromSeconds(6)); stop.Cancel(); await running;
        Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(source.Starts[0], source.Starts[1]) >= TimeSpan.FromMilliseconds(2200));
        Assert.Equal(2, source.Starts.Count);
    }

    sealed class Recovering : IBacktestingChartProjectionReader
    {
        int calls;
        public Task<BacktestingChartProjectionBatch> ReadAsync(BacktestingChartReadContext context, CommittedMarketChartCursor? after, int limit, CancellationToken token)
        {
            var call = Interlocked.Increment(ref calls);
            if (call == 2) throw new IOException("Synthetic observer read interruption.");
            return Task.FromResult(new BacktestingChartProjectionBatch(new(context.LogicalUtc, "price", call.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                false, [new("read/" + call, "price", "ES", "#61afef", context.LogicalUtc, call)]));
        }
    }

    [Fact]
    public async Task SuccessfulReadClearsCurrentFailureAndPreservesPriorPointsAndCumulativeFailureHistory()
    {
        using var f = new Fixture(); var publisher = f.Create(new Recovering());
        using var stop = new CancellationTokenSource(); var running = publisher.RunAsync(stop.Token);
        try
        {
            await Until(() => publisher.Metrics.ReadFailures == 1);
            var failed = await publisher.GetAsync(); Assert.NotNull(failed);
            Assert.Contains("observerRead", failed.NoCoverage.Keys); Assert.NotNull(failed.Metrics.LastFailureCode);
            Assert.Equal(1, failed.Metrics.HistoryPointCount);
            await Until(() => publisher.Metrics.PublishedRevisions >= 2);
            var recovered = await publisher.GetAsync(); Assert.NotNull(recovered);
            Assert.Null(recovered.Metrics.LastFailureCode); Assert.DoesNotContain("observerRead", recovered.NoCoverage.Keys);
            Assert.Equal(1, recovered.Metrics.ReadFailures); Assert.Equal(2, recovered.Metrics.HistoryPointCount);
            Assert.Equal(new[] { 1d, 3d }, recovered.Charts["price"].Series.Single().Points.Select(point => point[1]));
        }
        finally { stop.Cancel(); await running; }
        static async Task Until(Func<bool> done)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (!done()) await Task.Delay(10, timeout.Token);
        }
    }
}
