using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Research.FuturesItiHmm.Replay;

public sealed record ReplayTick(long EventNs, long ReceiveNs, long Sequence, decimal Price, int Size,
    int Instrument, int Publisher, int Flags, int Action, long SourceRow);
public sealed record ReplayEvent(string Id, string Session, string Segment, long AtNs, decimal Price,
    int CanonicalEvent, int Direction, double[] Raw, bool[] Mask, int Context,
    Guid? WaveId, bool DcAnchor, double[]? Geometry, string? Unavailable,
    IndicatorSnapshot Indicators, DetectorAudit Detector, WaveGeometry? WaveGeometry, EpisodeResolution? ResolvedAtTick);
public sealed record DetectorAudit(int Group, int SourceMode, double TrendPrice, double Extreme, double Reversal,
    double Threshold, double BandLevel, double BandSize, double Anchor, DailyItiAtrThreshold? LockedAtr);
public sealed record WaveGeometry(decimal DcPrice,decimal Threshold,StopAudit Stop,decimal? ProjectedExtension);
public sealed record ReplayWave(Guid Id, string Session, int Direction, long DcNs, long? TerminalNs,
    int? Label, string Reason, string DcSourceId, string? TerminalSourceId);
public sealed record ReplayResult(IReadOnlyList<ReplayEvent> Events, IReadOnlyList<ReplayWave> Waves,
    long SourceRows, int InitializationSeeds, string TickHash, string WarmupHash);

/// <summary>Read-only adapter for the existing archived trades-all.csv export. Identities use immutable file hash
/// plus original exported row ordinal, preserving legitimate identical trade records rather than value deduplication.</summary>
public static class MarketReplay
{
    public const long Minute = 60_000_000_000L;
    public static IEnumerable<ReplayTick> ReadTicks(string path)
    {
        using var reader = File.OpenText(path);
        if (reader.ReadLine() != "event_ns,receive_ns,sequence,price,size,instrument,publisher,flags,action")
            throw new InvalidDataException("Unrecognized original trade export schema.");
        string? line; long row = 0; (long Event, long Seq, long Receive) previous = (-1, -1, -1);
        while ((line = reader.ReadLine()) is not null)
        {
            var x = line.Split(',');
            if (x.Length != 9) throw new InvalidDataException("Malformed tick record.");
            long N(int i) => long.Parse(x[i], CultureInfo.InvariantCulture);
            var t = new ReplayTick(N(0), N(1), N(2), decimal.Parse(x[3], CultureInfo.InvariantCulture),
                checked((int)N(4)), checked((int)N(5)), checked((int)N(6)), checked((int)N(7)), checked((int)N(8)), ++row);
            var key = (t.EventNs, t.Sequence, t.ReceiveNs);
            if (key.CompareTo(previous) < 0 || t.ReceiveNs < t.EventNs || t.Price <= 0 || t.Price % .25m != 0
                || t.Size <= 0 || t.Action != 84 || t.Flags != 0)
                throw new InvalidDataException("Unsupported or unordered original trade record.");
            previous = key; yield return t;
        }
    }

    public static string Hash(string path) { using var f = File.OpenRead(path); return Convert.ToHexStringLower(SHA256.HashData(f)); }

    public static ReplayResult Run(string folder, DateOnly date, string contract, int instrument,
        long sessionStartNs, long predictionOpenNs, long cutoffNs, long sessionEndNs, Action<ReplayFrame>? observer = null)
    {
        if (!contract.StartsWith("ES20", StringComparison.Ordinal) || predictionOpenNs <= sessionStartNs
            || cutoffNs <= predictionOpenNs || sessionEndNs < cutoffNs)
            throw new ArgumentException("Explicit actual ES contract and qualified session bounds required.");
        var tickPath = Path.Combine(folder, "trades-all.csv"); var warmupPath = Path.Combine(folder, "warmup-bars.csv");
        var tickHash = Hash(tickPath); var warmHash = Hash(warmupPath);
        using var proof = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "historical-source-proof.json")));
        var p = proof.RootElement;
        if (p.GetProperty("canonical_sha256").GetString() != tickHash || p.GetProperty("warmup_sha256").GetString() != warmHash
            || p.GetProperty("contract").GetString() != contract || p.GetProperty("instrument").GetInt32() != instrument
            || !p.GetProperty("original_timestamps_preserved").GetBoolean())
            throw new InvalidDataException("Original export identity/hash proof failed.");
        var calendar = new Func<long, long, bool>(NormalScheduledBreak);
        var indicators = new QualifiedIndicators(contract, calendar);
        using (var warm = File.OpenText(warmupPath))
        {
            if (warm.ReadLine() != "intervalstart,intervalend,openprice,highprice,lowprice,closeprice,firstmarketevent,lastmarketevent")
                throw new InvalidDataException("Unrecognized warmup OHLC schema.");
            string? line;
            while ((line = warm.ReadLine()) is not null)
            {
                var x = line.Split(',');
                if (x.Length != 8) throw new InvalidDataException("Malformed warmup bar.");
                long Ns(string s) => checked((DateTimeOffset.Parse(s, CultureInfo.InvariantCulture).UtcTicks - DateTime.UnixEpoch.Ticks) * 100);
                var start = Ns(x[0]); var end = Ns(x[1]);
                if (end > sessionStartNs || Ns(x[6]) < start || Ns(x[7]) >= end) throw new InvalidDataException("Future/invalid warmup history.");
                decimal D(int i) => decimal.Parse(x[i], CultureInfo.InvariantCulture);
                indicators.Enqueue(new(start, end, D(2), D(3), D(4), D(5), end + 1_000_000_000L, LastMarketEventNs: Ns(x[7])), 5);
            }
        }
        indicators.At(sessionStartNs, sessionStartNs, sessionStartNs);
        var events = new List<ReplayEvent>(); var waves = new List<ReplayWave>();
        FuturesItiSignalV2ReadModel? detector = null; ResearchEpisode? episode = null; ReplayEvent? lastAccepted = null;
        BarBuilder? one = null, five = null; IndicatorSnapshot? latestSnapshot = null;
        long count = 0, lastNs = 0, previousEventNs = 0; int seeds = 0; bool finished = false;
        var session = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var tick in ReadTicks(tickPath))
        {
            count++;
            if (tick.EventNs < sessionStartNs || tick.EventNs >= sessionEndNs || tick.Instrument != instrument || tick.Publisher != 1)
                throw new InvalidDataException("Trade outside declared contract/session.");
            lastNs = tick.EventNs;
            if (tick.EventNs >= cutoffNs)
            {
                if (!finished)
                {
                    var hadWave = episode is not null;
                    Close(cutoffNs, false, "SessionCutoff"); finished = true;
                    if (hadWave && observer is not null && latestSnapshot is not null && detector is not null && lastAccepted is not null)
                        observer(ReplayFrame.Create(tick,latestSnapshot,detector,lastAccepted,null,null,waves[^1]));
                }
                continue;
            }
            AdvanceBars(tick);
            var expectedFive = (tick.EventNs - 1_000_000_000L) / (5 * Minute) * (5 * Minute);
            var expectedOne = (tick.EventNs - 1_000_000_000L) / Minute * Minute;
            var snapshot = indicators.At(tick.EventNs, expectedFive, expectedOne); latestSnapshot = snapshot;
            var atr = snapshot.Atr > 0 ? new DailyItiAtrThreshold(contract, (double)snapshot.Atr.Value,
                QualifiedIndicators.Utc(snapshot.FiveMinuteObservedNs), QualifiedIndicators.Utc(snapshot.FiveMinuteEndNs + 1_000_000_000L),
                snapshot.FiveMinuteEndNs) : null;
            var published = ResearchDetector.Advance(contract, date, tick.EventNs, tick.Price, atr, detector, out var signal);
            var isDc = published && signal.IntrinsicTimeMode == IntrinsicTimeModeType.TrendDirectionChanged;
            var sign = published && signal.IntrinsicTimeTrend == IntrinsicTimeTrendType.DownTrend ? -1 : 1;
            EpisodeResolution? resolvedAtTick=null;
            if (episode is not null)
            {
                episode.Advance(tick.EventNs, tick.Price, published ? signal.IntrinsicTimeMode : null,
                    published ? sign : null, published ? signal.BandLevel : null);
                if (episode.Resolution is not null)
                {resolvedAtTick=episode.Resolution;Close(tick.EventNs, false, "Resolved",$"{tickHash}:{tick.SourceRow}");}
            }
            if (!published)
            {
                if (observer is not null && detector is not null && lastAccepted is not null)
                    observer(ReplayFrame.Create(tick,snapshot,detector,lastAccepted,null,episode,
                        resolvedAtTick is null?null:waves[^1]));
                continue;
            }
            var bootstrap = detector is null;
            detector = signal;
            if (bootstrap) { seeds++; continue; }
            var canonical = ResearchDetector.Canonical(signal.IntrinsicTimeMode);
            if (canonical is null) continue;
            var id = $"{tickHash}:{tick.SourceRow}";
            if (isDc && tick.EventNs >= predictionOpenNs)
            {
                episode = new(contract, id, sign, tick.Price, TomasAI.IFM.Shared.AlgoMath.DecimalCompatibility.FromDouble(signal.Threshold),
                    tick.EventNs, cutoffNs, signal.DailyAtr!);
                episode.Advance(tick.EventNs, tick.Price);
            }
            var a = snapshot.Adx;
            var di = a is not null && a.Adx.HasValue ? (a.PlusDi + a.MinusDi == 0 ? 0 : (double)((a.PlusDi - a.MinusDi) / (a.PlusDi + a.MinusDi))) : double.NaN;
            var gap1 = snapshot.Atr > 0 && snapshot.Ema20.HasValue && snapshot.Ema50.HasValue
                ? (double)((snapshot.Ema20.Value - snapshot.Ema50.Value) / snapshot.Atr.Value) : double.NaN;
            var gap2 = snapshot.Atr > 0 && snapshot.Ema50.HasValue && snapshot.Ema200.HasValue
                ? (double)((snapshot.Ema50.Value - snapshot.Ema200.Value) / snapshot.Atr.Value) : double.NaN;
            double[] raw = [sign, a?.Adx is { } av ? (double)(av / 100) : double.NaN,
                a?.Change is { } ac ? (double)(ac / 100) : double.NaN, di, gap1, gap2,
                previousEventNs == 0 ? 0 : Math.Log(1 + (tick.EventNs - previousEventNs) / 1e9)];
            var mask = raw.Select(double.IsFinite).ToArray();
            var context = MarketContext.Classify(snapshot);
            double[]? geometry = null; WaveGeometry? geometryAudit=null; string? unavailable = episode is null ? "NoActiveWave" : null;
            if (episode is not null)
            {
                var target = ResearchDetector.Project(signal, tick.EventNs, tick.Price);
                geometryAudit=new(episode.DcPrice,episode.Threshold,episode.Stop!,target);
                if (!mask.All(v => v)) unavailable = "IndicatorsUnavailable";
                else if (!target.HasValue) unavailable = "ProjectionUnavailable";
                else geometry = [(double)(sign * (tick.Price - episode.Stop!.Stop) / episode.Threshold),
                    (double)(sign * (target.Value - tick.Price) / episode.Threshold), episode.Stop.Tightened ? 1 : 0,
                    (double)(sign * (episode.Stop.Extreme - episode.DcPrice) / episode.Threshold),
                    Math.Clamp((double)(cutoffNs - tick.EventNs) / (cutoffNs - predictionOpenNs), 0, 1)];
            }
            events.Add(new(id, session, session, tick.EventNs, tick.Price, canonical.Value, sign, raw, mask, context,
                episode?.Id, isDc && episode is not null, geometry, unavailable,snapshot,
                new(signal.IntrinsicTimeGroupId,(int)signal.IntrinsicTimeMode,signal.TrendPrice,signal.TrendExtreme,
                    signal.TrendReversal,signal.Threshold,signal.BandLevel,signal.BandSize,signal.BandAnchorPrice,signal.DailyAtr),
                geometryAudit,resolvedAtTick));
            lastAccepted = events[^1];
            if (observer is not null) observer(ReplayFrame.Create(tick,snapshot,signal,lastAccepted,lastAccepted,episode,
                resolvedAtTick is null?null:waves[^1]));
            previousEventNs = tick.EventNs;
        }
        if (count != p.GetProperty("rows").GetInt64() || count != p.GetProperty("preserved_rows").GetInt64())
            throw new InvalidDataException("Original trade row count mismatch.");
        if (!finished) Close(lastNs, true, "IncompleteHistory");
        return new(events.AsReadOnly(), waves.AsReadOnly(), count, seeds, tickHash, warmHash);

        void Close(long ns, bool censor, string reason,string? terminalSourceId=null)
        {
            if (episode is null) return;
            if (censor) episode.Censor(ns, reason);
            else if (episode.Resolution is null) episode.Advance(ns, episode.DcPrice);
            var r = episode.Resolution ?? throw new InvalidOperationException("Wave closed without a terminal reason.");
            waves.Add(new(episode.Id, session, episode.Direction, episode.DcNs, r.AtNs, r.Label, r.Reason,episode.DcSourceId,terminalSourceId)); episode = null;
        }
        void AdvanceBars(ReplayTick tick)
        {
            var completed = new List<(ResearchBar Bar, int Minutes)>();
            one = Advance(one, 1); five = Advance(five, 5);
            foreach (var item in completed.OrderBy(x => x.Bar.EndNs)) indicators.Enqueue(item.Bar, item.Minutes);
            BarBuilder Advance(BarBuilder? current, int minutes)
            {
                var start = tick.EventNs / (minutes * Minute) * (minutes * Minute);
                if (current is not null && current.Start != start)
                {
                    if (start != current.Start + minutes * Minute)
                        throw new InvalidDataException("Missing/empty scheduled interval requires qualified coverage and segmentation; cannot silently skip it.");
                    completed.Add((current.Finish(minutes), minutes)); current = null;
                }
                current ??= new(start, tick.Price);
                current.Add(tick.Price,tick.EventNs); return current;
            }
        }
    }

    sealed class BarBuilder(long start, decimal price)
    {
        public long Start { get; } = start;
        readonly decimal open = price;
        decimal high = price, low = price, close = price;
        long lastNs = start;
        public void Add(decimal p,long ns) { high = Math.Max(high, p); low = Math.Min(low, p); close = p; lastNs=ns; }
        public ResearchBar Finish(int minutes) => new(Start, Start + minutes * Minute, open, high, low, close,
            Start + minutes * Minute + 1_000_000_000L, LastMarketEventNs:lastNs);
    }
    public static bool NormalScheduledBreak(long beforeNs,long afterNs)
    {
        var zone=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var before=TimeZoneInfo.ConvertTimeFromUtc(QualifiedIndicators.Utc(beforeNs),zone);
        var after=TimeZoneInfo.ConvertTimeFromUtc(QualifiedIndicators.Utc(afterNs),zone);
        if(before.TimeOfDay!=TimeSpan.FromHours(17)||after.TimeOfDay!=TimeSpan.FromHours(18))return false;
        return before.Date==after.Date&&before.DayOfWeek is not (DayOfWeek.Friday or DayOfWeek.Saturday or DayOfWeek.Sunday)
            ||before.DayOfWeek==DayOfWeek.Friday&&after.DayOfWeek==DayOfWeek.Sunday&&after.Date==before.Date.AddDays(2);
    }
}
