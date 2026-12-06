using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;
using TomasAI.IFM.Research.FuturesItiHmm.Replay;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var worker = args.Length > 0 ? int.Parse(args[0], CultureInfo.InvariantCulture) : 0;
var workers = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 1;
var limit = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : int.MaxValue;
var mode = args.Length > 3 ? args[3] : null;
var plans = Archive.Load();
Directory.CreateDirectory(".test-results/es-daily-three-strategy-implementation/actor-parity");
for (var index = worker; index < plans.Length; index += workers)
{
    var plan = plans[index];
    if (mode is not null && plan.Mode != mode) continue;
    var output = $".test-results/es-daily-three-strategy-implementation/actor-parity/{plan.Key}.json";
    if (File.Exists(output)) continue;
    var replay = new Replay(plan); replay.Run();
    File.WriteAllText(output, JsonSerializer.Serialize(new { Plan = plan.Key, plan.Mode, Status = "Passed", CompatibilityMode = true,
        LiveOrders = false, PaidData = false, replay.Days, replay.Trades, replay.Candidates, replay.Rows }, Archive.Json));
    Console.WriteLine($"PASS {plan.Key}: {replay.Days} sessions, {replay.Trades.Count} trades, {replay.Rows} prices");
    if (--limit == 0) break;
}

sealed class Replay(Plan plan)
{
    readonly EsDailyOriginalAsymmetricDetector detector = new();
    readonly HoldNativeDetector hold = new();
    QualifiedIndicators indicators = new(plan.Contract, MarketReplay.NormalScheduledBreak);
    Five? five;
    EsDailySessionDefinition? state;
    DateOnly date;
    EsDailyEntryDecision? pending;
    EsDailyEntryDecision? filled;
    EsDailyPositionMonitoring? monitor;
    long dayOffset, entryRow, entryNs;
    decimal entry;
    decimal cost;
    double minimum, maximum, peak, drawdown;
    long sourceRow;
    EsDailyIndicatorEvidence? lastIndicators;
    bool eligible;
    public long Rows => sourceRow;
    public int Days { get; private set; }
    public List<object> Candidates { get; } = [];
    public List<object> Trades { get; } = [];

    public void Run()
    {
        using var reader = new BinaryReader(new FileStream(plan.Output, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20));
        using var volumes = new Volumes(plan);
        while (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            var start = reader.ReadInt64(); decimal open, high, low, close; long volume;
            if (plan.Raw) { var price = reader.ReadInt32(); close = price / 4m; open = high = low = close; volume = volumes.Read(start, price); }
            else { open = reader.ReadInt32() / 4m; high = reader.ReadInt32() / 4m; low = reader.ReadInt32() / 4m; close = reader.ReadInt32() / 4m; volume = checked((long)reader.ReadUInt64()); }
            sourceRow++; var ns = plan.Raw ? start : start + Archive.Second;
            var local = TimeZoneInfo.ConvertTimeFromUtc(QualifiedIndicators.Utc(start), Archive.Eastern);
            var day = DateOnly.FromDateTime(local); if (local.Hour >= 18) day = day.AddDays(1);
            if (day != date) { Finish(); Begin(day); }
            var bucket = start / (300 * Archive.Second) * (300 * Archive.Second);
            if (five is not null && five.Start != bucket) { indicators.Enqueue(five.Finish(), 5); five = null; }
            five ??= new(bucket, open); five.Add(high, low, close, plan.Raw ? start : start + Archive.Second - 100);
            var values = indicators.At(ns, (plan.Raw ? ns - Archive.Second : start) / (300 * Archive.Second) * (300 * Archive.Second), 0);
            if (state is null) continue;
            var atrReady = values.Atr is > 0;
            var bar = values.FiveMinuteEndNs;
            // Neutral, unscored pre-EMA bootstrap context is compatibility-only.
            // It cannot create an aligned DC; all scored DCs require real EMA200.
            var warm = values.Ema20.HasValue && values.Ema50.HasValue && values.Ema200.HasValue;
            var evidence = atrReady ? new EsDailyIndicatorEvidence { BarEndNs = bar, PublishedNs = bar + Archive.Second,
                EmaEventId = Archive.Identity($"EMA|{plan.Contract}|{bar}"), AtrEventId = Archive.Identity($"ATR|{plan.Contract}|{bar}"),
                Ema20 = warm ? (double)values.Ema20!.Value : 1, Ema50 = warm ? (double)values.Ema50!.Value : 1,
                Ema200 = warm ? (double)values.Ema200!.Value : 1, Atr14 = (double)values.Atr!.Value }
                : lastIndicators ?? new EsDailyIndicatorEvidence { BarEndNs = (ns-Archive.Second)/(300*Archive.Second)*(300*Archive.Second),
                    PublishedNs = (ns-Archive.Second)/(300*Archive.Second)*(300*Archive.Second)+Archive.Second,
                    EmaEventId = Archive.Identity("unscored-EMA-bootstrap"), AtrEventId = Archive.Identity("unscored-ATR-bootstrap"),
                    Ema20 = 1, Ema50 = 1, Ema200 = 1, Atr14 = 1 };
            if (evidence.PublishedNs > ns) throw new InvalidDataException("Future compatibility cohort.");
            var ordinal = sourceRow - dayOffset;
            if (state.LastOrdinal == 0 && ordinal > 1) state = state with { LastOrdinal = ordinal - 1 };
            if (state.Completed) continue;
            if (volume <= 0) throw new InvalidDataException($"Non-positive source size: {plan.Key}/{sourceRow}");
            Step(new(ordinal, ns, close, volume, evidence), atrReady);
            lastIndicators = evidence;
        }
        Finish();
    }

    void Begin(DateOnly day)
    {
        date = day; dayOffset = sourceRow - 1; pending = filled = null; monitor = null; lastIndicators = null;
        if (plan.Daily)
        {
            indicators = new(plan.Contract, MarketReplay.NormalScheduledBreak); five = null;
            using var warmup = File.OpenText(plan.Warmup![day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)]);
            warmup.ReadLine(); string? line;
            while ((line = warmup.ReadLine()) is not null)
            {
                var fields = line.Split(',');
                long N(int i) => (DateTimeOffset.Parse(fields[i], CultureInfo.InvariantCulture).UtcTicks - DateTime.UnixEpoch.Ticks) * 100;
                decimal V(int i) => decimal.Parse(fields[i], CultureInfo.InvariantCulture);
                indicators.Enqueue(new ResearchBar(N(0), N(1), V(2), V(3), V(4), V(5), N(1) + Archive.Second, LastMarketEventNs: N(7)), 5);
            }
        }
        if (!Archive.History.TryGetValue((plan.Mode, day), out var historical)) { state = null; return; }
        eligible = historical.Eligible;
        var scope = Archive.Identity("Offline|" + plan.Mode); var id = new EsDailySessionEntityId(scope, day, plan.Contract, historical.SourceLineage);
        var context = Archive.Pressure(plan.Mode, day, scope); var guard = Archive.Guard(plan.Mode, day, scope);
        var early = plan.Calendar[day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)];
        state = new() { Id = id, Activation = new() { SourceEpoch = Archive.Identity(id.Format()), CaptureOnly = !eligible || guard is null,
            SourceResolution = historical.SourceResolution,
            RthOpenUtc = Archive.At(day, 9, 30), FlattenUtc = Archive.At(day, early ? 12 : 15, early ? 45 : 55),
            History = context.Context, PriorEligibleSessions = context.Prior, Guard = guard!, CalendarVersion = "FrozenResearchCalendar.v1" } };
    }

    void Step(EsDailySourceFrame frame, bool advanceNative)
    {
        var before = state!;
        var calculation = advanceNative ? (TomasAI.IFM.Domain.MarketData.Analytics.Shared.IEsDailyNativeDetector)detector : hold;
        var next = EsDailySessionCalculation.Observe(before, frame, calculation);
        var bullExtension = !ReferenceEquals(before.BullNative, next.BullNative)
            && next.BullNative?.IntrinsicTimeMode == TomasAI.IFM.Domain.MarketData.Analytics.Shared.IntrinsicTimeModeType.TrendOvershootExtended;
        var bearExtension = !ReferenceEquals(before.BearNative, next.BearNative)
            && next.BearNative?.IntrinsicTimeMode == TomasAI.IFM.Domain.MarketData.Analytics.Shared.IntrinsicTimeModeType.TrendOvershootExtended;
        var source = new EsDailyMonitoringFrame(before.Activation.SourceEpoch, plan.Contract, date, frame.Ordinal, frame.EventNs, frame.Price, frame.Size,
            bullExtension, next.BullNative?.IntrinsicTimeTrend == TomasAI.IFM.Domain.MarketData.Analytics.Shared.IntrinsicTimeTrendType.UpTrend ? 1 : -1,
            bearExtension, next.BearNative?.IntrinsicTimeTrend == TomasAI.IFM.Domain.MarketData.Analytics.Shared.IntrinsicTimeTrendType.UpTrend ? 1 : -1);
        var released = false;
        if (pending is { } decision)
        {
            var end = EsDailyDecisionSourceVerifier.EntryWindowEnd(before.Activation, decision)!.Value;
            var wave = decision.Policy == "ES.Daily.AfternoonBear.ExtensionShort.v1" ? next.BearWave : next.BullWave;
            var target = decision.Policy == "ES.Daily.AfternoonBear.ExtensionShort.v1" ? frame.Price - 7.5m : decision.SignalTarget;
            var allowed = frame.EventNs < Archive.Ns(end) && frame.EventNs < Archive.Ns(before.Activation.FlattenUtc)
                && (decision.Policy == "ES.Daily.MorningBull.GuardedEntry.v1" || wave?.DcOrdinal == decision.DcOrdinal)
                && target is not null && decision.TradeDirection * (target.Value - frame.Price) > 0;
            if (allowed)
            {
                var evidence = new EsDailyEntryEvidence { SessionId = before.Id, Decision = decision, SourceEpoch = before.Activation.SourceEpoch,
                    EntryWindowEndUtc = end, FlattenAtUtc = before.Activation.FlattenUtc };
                monitor = EsDailyMonitoring.Start(evidence, Archive.Identity(decision.Id.ToString("N")), frame.Price, frame.EventNs,
                    frame.Ordinal, decision.TrailDistance, true, end);
                filled = decision; entry = frame.Price; entryRow = sourceRow; entryNs = frame.EventNs;
                cost = date < new DateOnly(2026, 7, 1) ? 29.50m : 29.48m; minimum = maximum = peak = drawdown = 0;
            }
            else released = true;
            pending = null;
        }
        if (monitor is not null)
        {
            monitor = EsDailyMonitoring.Observe(monitor, source);
            var mark = (double)(monitor.Direction * (frame.Price - entry) * 50 - cost / 2);
            minimum = Math.Min(minimum, mark); maximum = Math.Max(maximum, mark); peak = Math.Max(peak, mark); drawdown = Math.Max(drawdown, peak - mark);
            if (monitor.ExitReason is not null)
            {
                var gross = monitor.Direction * (frame.Price - entry) * 50; var net = gross - cost;
                minimum = Math.Min(minimum, (double)net); maximum = Math.Max(maximum, (double)net); peak = Math.Max(peak, (double)net);
                drawdown = Math.Max(drawdown, peak - (double)net);
                var branch = Branch(filled!); var clock = filled!.Clock.ToString();
                Trades.Add(new { Mode = plan.Mode, Date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Contract = plan.Contract,
                    Branch = branch, Clock = clock, OfferID = $"{clock}:{branch}:{date:yyyy-MM-dd}:{filled.DcOrdinal + dayOffset}:{filled.SignalOrdinal + dayOffset}",
                    SignalRow = filled.SignalOrdinal + dayOffset, SignalNs = filled.SignalNs, DCRow = filled.DcOrdinal + dayOffset, DCNs = filled.DcNs,
                    EntryRow = entryRow, EntryNs = entryNs, ExitRow = sourceRow, ExitNs = frame.EventNs, EntryPrice = entry, ExitPrice = frame.Price,
                    Direction = monitor.Direction, Threshold = filled.Threshold, Distance = filled.TrailDistance, Target = monitor.Target,
                    Fraction = filled.EntryFraction, Reason = Reason(monitor.ExitReason), Gross = gross, Costs = cost, Net = net,
                    Min = minimum, Max = maximum, LocalDrawdown = drawdown });
                monitor = null; filled = null; released = true;
            }
        }
        if (released)
        {
            // Exact archived execution convention: simulated settlement releases
            // capacity on the exit/no-fill row. This is not a broker/ledger claim.
            before = before with { CapacityDecisionId = null };
            next = EsDailySessionCalculation.Observe(before, frame, calculation);
        }
        foreach (var candidate in next.Decisions.Skip(before.Decisions.Length))
        {
            Candidates.Add(new { Mode = plan.Mode, Date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), candidate.Policy,
                DCRow = candidate.DcOrdinal + dayOffset, SignalRow = candidate.SignalOrdinal + dayOffset, candidate.Pressure, candidate.Accepted, candidate.Reason });
            if (candidate.Accepted) pending = candidate;
        }
        state = next;
    }

    string Branch(EsDailyEntryDecision decision) => decision.Policy switch
    {
        "ES.Daily.MorningBull.GuardedEntry.v1" => "MorningBull", "ES.Daily.AfternoonBull.ExtensionFade.v1" => "AfternoonBull",
        _ => decision.SignalNs < Archive.Ns(Archive.At(date, 15)) ? "EarlyBearExtension" : "LateBearExtension"
    };
    static string Reason(string reason) => reason switch { "PLAN.ES_DAILY.TRAILING_STOP" => "Stop", "PLAN.ES_DAILY.NATIVE_EXTENSION" => "Extension",
        "PLAN.ES_DAILY.PRICE_TARGET" => "PriceTarget", "PLAN.ES_DAILY.SESSION_FLATTEN" => "Cutoff", _ => reason };
    void Finish()
    {
        if (state is null) return;
        if (eligible && !state.Completed && lastIndicators is not null) throw new InvalidDataException($"Missing cutoff source: {plan.Key}/{date}");
        if (monitor is not null) throw new InvalidDataException($"Unclosed compatibility position: {plan.Key}/{date}");
        if (eligible)
        {
            var expected = Archive.History[(plan.Mode, date)];
            var actualRows = state.MorningRows.OrderBy(row => row.DcNs).ToArray(); var expectedRows = expected.MorningRows.OrderBy(row => row.DcNs).ToArray();
            if (actualRows.Length != expectedRows.Length) throw new InvalidDataException($"Morning DC count {plan.Key}/{date}: {actualRows.Length} != {expectedRows.Length}");
            for (var i = 0; i < actualRows.Length; i++)
            {
                var a = actualRows[i]; var e = expectedRows[i];
                if (a.DcNs != e.DcNs || Math.Abs(a.AtrRatio-e.AtrRatio)>1e-10 || Math.Abs(a.ReversalEfficiency-e.ReversalEfficiency)>1e-10
                    || Math.Abs(a.VwapDistanceT-e.VwapDistanceT)>1e-10 || Math.Abs(a.RthReturnT-e.RthReturnT)>1e-10
                    || a.First15DownsideT.HasValue != e.First15DownsideT.HasValue || a.First15DownsideT is { } downside && Math.Abs(downside-e.First15DownsideT!.Value)>1e-10)
                    throw new InvalidDataException($"DC feature mismatch {plan.Key}/{date}/{a.DcNs}: {JsonSerializer.Serialize(a)} != {JsonSerializer.Serialize(e)}");
            }
            var actualWaves = state.HistoricalWaves.OrderBy(w => w.Clock).ThenBy(w => w.DcNs).ToArray();
            var expectedWaves = expected.Waves.OrderBy(w => w.Clock).ThenBy(w => w.DcNs).ToArray();
            if (!actualWaves.SequenceEqual(expectedWaves)) throw new InvalidDataException($"Resolved wave context mismatch {plan.Key}/{date}");
        }
        Days++;
    }
}

sealed class HoldNativeDetector : TomasAI.IFM.Domain.MarketData.Analytics.Shared.IEsDailyNativeDetector
{
    public string Policy => "ES.ITI.OriginalAsymmetric.v1";
    public TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels.FuturesItiSignalV2ReadModel? Advance(string contract, DateOnly date,
        DateTime atUtc, double price, double threshold, TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels.FuturesItiSignalV2ReadModel? previous) => null;
}

sealed class Five(long start, decimal open)
{
    public long Start = start; readonly decimal initialOpen = open; decimal high = open, low = open, close = open; long last = start;
    public void Add(decimal h, decimal l, decimal c, long ns) { high = Math.Max(high, h); low = Math.Min(low, l); close = c; last = ns; }
    public ResearchBar Finish() => new(Start, Start + 300 * Archive.Second, initialOpen, high, low, close,
        Start + 301 * Archive.Second, LastMarketEventNs: last);
}
