using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Shared.MarketData.Contracts.Historical;

namespace TomasAI.IFM.Application.Backtesting.Replay;

public sealed record ReplayWarmupBarSource(string Dataset, string SourceSha256, string PreparedPath,
    long PreparedLength, string PreparedSha256, string Contract, string ProviderSymbol, uint Instrument,
    ushort Publisher, DateTimeOffset CoverageStartUtc, DateTimeOffset CoverageExclusiveEndUtc, int OriginalBarSeconds = 60,
    long? MinimumPriceIncrementNanounits = null);

/// <summary>Immutable original second/minute OHLCV for seed preparation only. It exposes
/// no executable quote or tick interface. Completed bars have no captured receive
/// timestamp; this distinction is retained rather than inventing trade precision.</summary>
public sealed class ReplayWarmupBarArchive
{
    readonly SortedDictionary<DateTimeOffset, HistoricalProviderRecord> minutes;
    readonly SortedDictionary<DateTimeOffset, HistoricalProviderRecord> seconds;
    readonly ReplayTimeProvider clock;
    public ReplayWarmupBarSource Source { get; }
    public IReadOnlyList<ReplayWarmupBarSource> Sources { get; }
    public int SourceRows { get; }
    public int MinuteCount => minutes.Count;
    public bool HasCapturedReceiveTimestamp => false;
    ReplayWarmupBarArchive(ReplayWarmupBarSource source, ReplayTimeProvider clock,
        SortedDictionary<DateTimeOffset, HistoricalProviderRecord> minutes,
        SortedDictionary<DateTimeOffset, HistoricalProviderRecord> seconds, int rows)
        : this([source], clock, minutes, seconds, rows) { }

    ReplayWarmupBarArchive(IReadOnlyList<ReplayWarmupBarSource> sources, ReplayTimeProvider clock,
        SortedDictionary<DateTimeOffset, HistoricalProviderRecord> minutes,
        SortedDictionary<DateTimeOffset, HistoricalProviderRecord> seconds, int rows)
    {
        Sources = Array.AsReadOnly(sources.ToArray()); Source = Sources[^1];
        (this.clock, this.minutes, this.seconds, SourceRows) = (clock, minutes, seconds, rows);
    }

    /// <summary>Combines verified seed observations without expanding lower-resolution
    /// bars or claiming that a gap between archives has provider coverage.</summary>
    public static ReplayWarmupBarArchive Merge(IReadOnlyList<ReplayWarmupBarArchive> archives, ReplayTimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(archives); ArgumentNullException.ThrowIfNull(clock);
        if (archives.Count is < 1 or > 8 || archives.Any(a => a is null)) throw new ArgumentException("One to eight verified seed archives are required.", nameof(archives));
        var first = archives[0].Source;
        var sources = archives.SelectMany(a => a.Sources).ToArray();
        if (sources.Length > 8 || sources.Any(s => s.Contract != first.Contract || s.Dataset != first.Dataset
            || s.ProviderSymbol != first.ProviderSymbol || s.Instrument != first.Instrument || s.Publisher != first.Publisher
            || Tick(s) != Tick(first)))
            throw new InvalidDataException("REPLAY.WARMUP_MERGE_IDENTITY_MISMATCH");
        SortedDictionary<DateTimeOffset, HistoricalProviderRecord> minutes = [], seconds = [];
        foreach (var archive in archives)
        {
            archive.RequireClock(clock);
            Add(archive.minutes, minutes); Add(archive.seconds, seconds);
        }
        return new(sources, clock, minutes, seconds, archives.Sum(a => a.SourceRows));
        static void Add(SortedDictionary<DateTimeOffset, HistoricalProviderRecord> from, SortedDictionary<DateTimeOffset, HistoricalProviderRecord> to)
        {
            foreach (var (at, record) in from)
                if (!to.TryAdd(at, record) && to[at] != record) throw new InvalidDataException("REPLAY.WARMUP_MERGE_CONFLICT");
        }
    }

    bool Covers(DateTimeOffset start, DateTimeOffset end, bool originalSeconds = false)
    {
        var reached = start;
        foreach (var source in Sources.Where(s => !originalSeconds || s.OriginalBarSeconds == 1).OrderBy(s => s.CoverageStartUtc))
        {
            if (source.CoverageExclusiveEndUtc <= reached) continue;
            if (source.CoverageStartUtc > reached) return false;
            reached = source.CoverageExclusiveEndUtc;
            if (reached >= end) return true;
        }
        return false;
    }

    internal void RequireClock(ReplayTimeProvider expected)
    { if (!ReferenceEquals(clock, expected)) throw new InvalidOperationException("REPLAY.WARMUP_CLOCK_OWNER_MISMATCH"); }

    public static async Task<ReplayWarmupBarArchive> OpenAsync(ReplayWarmupBarSource source,
        ReplayTimeProvider clock, CancellationToken physicalCancellation)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(clock);
        var es = source.Dataset == "GLBX.MDP3" && source.Contract?.StartsWith("ES", StringComparison.Ordinal) == true;
        var vx = source.Dataset == "XCBF.PITCH" && source.Contract?.StartsWith("VX", StringComparison.Ordinal) == true;
        var tick = Tick(source);
        if (!(es || vx) || tick <= 0 || es && tick != 250_000_000 || !Hash(source.SourceSha256) || source.PreparedLength is < 8 or > 256 * 1024 * 1024
            || source.Instrument == 0 || source.Publisher == 0 || string.IsNullOrWhiteSpace(source.Contract)
            || source.Contract.Length != 10 || !DateOnly.TryParseExact(source.Contract[2..], "yyyyMMdd", out _)
            || string.IsNullOrWhiteSpace(source.ProviderSymbol) || source.CoverageStartUtc.Offset != TimeSpan.Zero
            || source.CoverageExclusiveEndUtc.Offset != TimeSpan.Zero || source.CoverageStartUtc >= source.CoverageExclusiveEndUtc
            || source.OriginalBarSeconds is not (1 or 60) || source.CoverageStartUtc.UtcTicks % TimeSpan.TicksPerMinute != 0
            || source.CoverageExclusiveEndUtc.UtcTicks % TimeSpan.TicksPerMinute != 0)
            throw new ArgumentException("A frozen ES/GLBX or VX/XCBF bar source with explicit coverage and economics is required.");
        await using var archive = await VerifiedReplayArchive.OpenAsync(source.PreparedPath, source.PreparedLength,
            source.PreparedSha256, physicalCancellation).ConfigureAwait(false);
        var minutes = new SortedDictionary<DateTimeOffset, HistoricalProviderRecord>(); int rows = 0;
        var seconds = new SortedDictionary<DateTimeOffset, HistoricalProviderRecord>();
        HistoricalProviderRecord? previous = null;
        await foreach (var row in ReplayPreparedJson.ReadAsync(archive.Input, source.Dataset, source.SourceSha256,
            512_000, physicalCancellation).ConfigureAwait(false))
        {
            rows++;
            using var document = JsonDocument.Parse(row.Json);
            var json = document.RootElement; var hd = json.GetProperty("hd");
            var ns = Integer(hd, "ts_event");
            if (Integer(hd, "rtype") != (source.OriginalBarSeconds == 60 ? 33 : 32) || Integer(hd, "instrument_id") != source.Instrument
                || Integer(hd, "publisher_id") != source.Publisher || ns <= 0 || ns % (source.OriginalBarSeconds * 1_000_000_000L) != 0
                || json.TryGetProperty("ts_recv", out _))
                throw new InvalidDataException("REPLAY.WARMUP_BAR_SOURCE_IDENTITY_INVALID");
            var at = DateTimeOffset.UnixEpoch.AddTicks(ns / 100);
            if (at < source.CoverageStartUtc || at.AddSeconds(source.OriginalBarSeconds) > source.CoverageExclusiveEndUtc)
                throw new InvalidDataException("REPLAY.WARMUP_BAR_OUTSIDE_FROZEN_COVERAGE");
            long open = Integer(json, "open"), high = Integer(json, "high"), low = Integer(json, "low"), close = Integer(json, "close"), volume = Integer(json, "volume");
            if (low <= 0 || low > Math.Min(open, close) || high < Math.Max(open, close) || low > high || volume < 0
                || new[] { open, high, low, close }.Any(v => v == long.MaxValue || v % tick != 0))
                throw new InvalidDataException("REPLAY.WARMUP_BAR_ECONOMICS_INVALID");
            var record = new HistoricalProviderRecord { Kind = HistoricalProviderRecordKind.Ohlcv, Symbol = source.ProviderSymbol,
                InstrumentId = source.Instrument.ToString(CultureInfo.InvariantCulture), PublisherId = source.Publisher.ToString(CultureInfo.InvariantCulture),
                EventTimestampUtc = at, Open = open / 1_000_000_000m, High = high / 1_000_000_000m,
                Low = low / 1_000_000_000m, CloseOrPrice = close / 1_000_000_000m, VolumeOrSize = volume };
            if (previous is not null && (at < previous.EventTimestampUtc || at == previous.EventTimestampUtc && previous != record))
                throw new InvalidDataException("REPLAY.WARMUP_BAR_CONFLICT");
            if (previous is not null && at == previous.EventTimestampUtc) continue;
            previous = record;
            if (source.OriginalBarSeconds == 1) seconds.Add(at, record);
            var minute = new DateTimeOffset(at.UtcTicks - at.UtcTicks % TimeSpan.TicksPerMinute, TimeSpan.Zero);
            // Only OHLCV aggregation is performed. Source second bars are never
            // expanded into executions, BBOs or invented exact price-volume.
            if (minutes.TryGetValue(minute, out var existing))
                minutes[minute] = existing with { High = Math.Max(existing.High, record.High), Low = Math.Min(existing.Low, record.Low),
                    CloseOrPrice = record.CloseOrPrice, VolumeOrSize = checked(existing.VolumeOrSize + record.VolumeOrSize) };
            else minutes[minute] = record with { EventTimestampUtc = minute };
        }
        if (minutes.Count == 0) throw new ReplayNoCoverageException("OriginalMinuteWarmupBars");
        return new(source, clock, minutes, seconds, rows);
    }

    public FuturesTradeSessionBarReadModel[] ReadSeed(string contract, TimeFrameType frame, int count,
        bool allowQuietMinutes, IMarketSessionCalendar calendar, DateTimeOffset? asOfUtc = null)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        var now = asOfUtc ?? clock.GetUtcNow();
        if (now.Offset != TimeSpan.Zero || now > clock.GetUtcNow())
            throw new InvalidOperationException("REPLAY.WARMUP_FUTURE_CUTOFF");
        if (contract == Source.Contract && frame == TimeFrameType.FifteenSeconds)
            return ReadSecondSeed(contract, count, calendar, now);
        if (contract != Source.Contract || frame is not (TimeFrameType.OneMinute or TimeFrameType.FiveMinutes
            or TimeFrameType.FifteenMinutes or TimeFrameType.OneHour or TimeFrameType.FourHours or TimeFrameType.Daily))
            throw new ReplayNoCoverageException("MinuteWarmup:" + contract + ":" + frame);
        var windows = RsiHistoricalSeedWindowModel.Create(frame, count, now, calendar);
        if (windows.Length != count) throw new ReplayNoCoverageException("CompletedSeedWindows");
        var result = new List<FuturesTradeSessionBarReadModel>(count);
        var validation = new FuturesTradeSessionBarReadModelValidationRules();
        foreach (var window in windows)
        {
            if (!Covers(window.StartUtc, window.EndUtc))
                throw new ReplayNoCoverageException("MinuteWarmupCoverage:" + window.StartUtc.ToString("O"));
            var selected = new List<HistoricalProviderRecord>();
            for (var at = window.StartUtc; at < window.EndUtc; at = at.AddMinutes(1))
            {
                if (minutes.TryGetValue(at, out var record)) selected.Add(record);
                else if (!allowQuietMinutes) throw new ReplayNoCoverageException("MinuteWarmupGap:" + at.ToString("O"));
            }
            if (selected.Count == 0) throw new ReplayNoCoverageException("EmptySeedWindow");
            var bar = HistoricalMinuteSeedBarFactory.Create(contract, frame, window, now, selected, allowQuietMinutes);
            if (validation.Execute(bar).Length != 0) throw new InvalidDataException("REPLAY.WARMUP_SEED_VALIDATION_FAILED");
            result.Add(bar);
        }
        return result.ToArray();
    }

    FuturesTradeSessionBarReadModel[] ReadSecondSeed(string contract, int count, IMarketSessionCalendar calendar, DateTimeOffset now)
    {
        if (!Sources.Any(s => s.OriginalBarSeconds == 1)) throw new ReplayNoCoverageException("OriginalSecondBarsRequired:FifteenSeconds");
        var windows = RsiHistoricalSeedWindowModel.Create(TimeFrameType.FifteenSeconds, count, now, calendar);
        if (windows.Length != count) throw new ReplayNoCoverageException("CompletedSecondSeedWindows");
        var result = new List<FuturesTradeSessionBarReadModel>(count);
        var validation = new FuturesTradeSessionBarReadModelValidationRules();
        foreach (var window in windows)
        {
            if (!Covers(window.StartUtc, window.EndUtc, originalSeconds: true))
                throw new ReplayNoCoverageException("SecondWarmupCoverage:" + window.StartUtc.ToString("O"));
            var selected = new List<HistoricalProviderRecord>();
            for (var at = window.StartUtc; at < window.EndUtc; at = at.AddSeconds(1))
                if (seconds.TryGetValue(at, out var record)) selected.Add(record);
            // Missing provider second bars are not executions or flat candles.
            // Aggregate only recorded observations; a wholly empty window cannot
            // initialize an indicator even under the EMA quiet-minute policy.
            if (selected.Count == 0) throw new ReplayNoCoverageException("EmptySecondSeedWindow:" + window.StartUtc.ToString("O"));
            var series = MarketSeriesIdentity.ForContract(contract);
            var bar = new FuturesTradeSessionBarReadModel
            {
                MarketSeriesIdentity = series, ObservationId = FuturesTradeSessionBarId.Create(series, TimeFrameType.FifteenSeconds, window.EndUtc, 0),
                ContractId = contract, ValueDate = window.ValueDate, TimeFrame = TimeFrameType.FifteenSeconds,
                IntervalStartUtc = window.StartUtc, IntervalEndUtc = window.EndUtc,
                Open = selected[0].Open, High = selected.Max(r => r.High), Low = selected.Min(r => r.Low),
                Close = selected[^1].CloseOrPrice, Volume = selected.Sum(r => (decimal)r.VolumeOrSize),
                FirstMarketEventUtc = selected[0].EventTimestampUtc, LastMarketEventUtc = selected[^1].EventTimestampUtc,
                CalculatedAtUtc = now, IsComplete = true, IsValid = true, CalculationVersion = "databento-historical-second-seed-v1",
                CalculationMethod = TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common.MarketSignalCalculationMethod.NormalizedHistoricalAggregate
            };
            if (validation.Execute(bar).Length != 0) throw new InvalidDataException("REPLAY.SECOND_WARMUP_SEED_VALIDATION_FAILED");
            result.Add(bar);
        }
        return result.ToArray();
    }

    static long Tick(ReplayWarmupBarSource source) => source.MinimumPriceIncrementNanounits
        ?? (source.Dataset == "GLBX.MDP3" && source.Contract?.StartsWith("ES", StringComparison.Ordinal) == true ? 250_000_000 : 0);
    static bool Hash(string value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigitLower);
    static long Integer(JsonElement row, string name)
    {
        var value = row.GetProperty(name);
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)) return number;
        if (value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number)) return number;
        throw new InvalidDataException("REPLAY.WARMUP_SOURCE_INTEGER_INVALID:" + name);
    }
}
