using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;

static class Archive
{
    public const string Root = ".test-results/iti-atr-scaled-transfer-v1";
    public static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    public const long Second = 1_000_000_000;
    public static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, WriteIndented = false };
    public static Guid Identity(string text) => new(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 16));
    public static DateTime At(DateOnly date, int hour, int minute = 0) => TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new(hour, minute)), Eastern);
    public static long Ns(DateTime utc) => (utc.Ticks - DateTime.UnixEpoch.Ticks) * 100;
    public static JsonElement Read(string file) { using var value = JsonDocument.Parse(File.ReadAllText(file)); return value.RootElement.Clone(); }
    public static double Number(this JsonElement value, string name) => value.GetProperty(name).GetDouble();
    public static string Text(this JsonElement value, string name) => value.GetProperty(name).GetString()!;
    public static readonly Dictionary<(string Mode, DateOnly Date), EsDailyHistorySession> History = [];
    public static readonly Dictionary<(string Mode, string Month), JsonElement> Folds = [];
    public static readonly Dictionary<string, string> Volumes = [];
    public static Plan[] Load()
    {
        var plans = JsonSerializer.Deserialize<Plan[]>(File.ReadAllText(Root + "/plans.json"), Json)!;
        foreach (var fold in Read(Root + "/folds.json").EnumerateArray().Where(fold => fold.Text("Clock") == "Bull"))
            Folds[(fold.Text("Mode"), fold.Text("Month"))] = fold.Clone();
        foreach (var volume in Read(".test-results/iti-morning-entry-condition-v1/volume-inputs.json").EnumerateArray())
            Volumes[volume.Text("Contract")] = volume.Text("Path");
        foreach (var plan in plans)
        {
            var source = Read($"{Root}/extracted/{plan.Key}.json");
            var waves = source.GetProperty("Waves").EnumerateArray().Where(row => row.Text("Clock") is "Bull" or "Bear").ToArray();
            var morning = source.GetProperty("Morning").EnumerateArray().Where(row => row.Text("ID").Contains(":Bull:", StringComparison.Ordinal)).ToArray();
            foreach (var day in source.GetProperty("Sessions").EnumerateArray())
            {
                var date = DateOnly.Parse(day.Text("Date"), CultureInfo.InvariantCulture);
                var id = plan.Mode + "|" + plan.Contract + "|" + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var early = plan.Calendar[day.Text("Date")];
                History[(plan.Mode, date)] = new()
                {
                    Date = date, Contract = plan.Contract, Eligible = day.GetProperty("Eligible").GetBoolean(),
                    EligibilityReason = "FrozenArchiveSourceQualification", SourceLineage = plan.Raw ? "RawWithInitialBarCalibration.v1" : "CompletedSecondBars.v1",
                    SourceResolution = plan.Raw ? "RawTrades.v1" : "CompletedSecondBars.v1", SourceOrdinal = day.GetProperty("Rows").GetInt64(),
                    CompletionEventId = Identity(id), CompletionEventLogId = date.DayNumber, CompletionStreamVersion = 1,
                    CompletedThroughNs = Ns(At(date, early ? 12 : 15, early ? 45 : 55)),
                    Waves = waves.Where(row => row.Text("Date") == day.Text("Date")).Select(row => new EsDailyHistoricalWave(
                        row.Text("Clock") == "Bull" ? EsDailyHistoryClock.Bull : EsDailyHistoryClock.Bear,
                        row.GetProperty("Direction").GetInt32(), row.GetProperty("DCNs").GetInt64(), row.GetProperty("EndNs").GetInt64(),
                        row.GetProperty("ReachedExtension").GetBoolean(), row.GetProperty("Resolved").GetBoolean())).ToArray(),
                    MorningRows = morning.Where(row => row.Text("Date") == day.Text("Date")).Select(row =>
                    {
                        var f = row.GetProperty("Features"); var signal = row.GetProperty("Signal15");
                        return new EsDailyMorningHistoryRow(row.GetProperty("DCNs").GetInt64(), f.Number("ATRRatio"), f.Number("ReversalEfficiency"),
                            f.Number("DCVWAPDistanceT"), f.Number("DCRTHReturnT"), signal.ValueKind == JsonValueKind.Null ? null : signal.Number("DownsideT"));
                    }).ToArray()
                };
            }
        }
        return plans;
    }

    public static (EsDailyHistoryDefinition Context, DateOnly[] Prior) Pressure(string mode, DateOnly date, Guid scope)
    {
        var prior = History.Where(row => row.Key.Mode == mode && row.Key.Date < date && row.Value.Eligible)
            .OrderByDescending(row => row.Key.Date).Take(5).Select(row => row.Key.Date).Order().ToArray();
        return (new(new(scope, mode == "Ticks" ? "RawWithInitialBarCalibration.v1" : "CompletedSecondBars.v1"), 1,
            prior.Select(day => History[(mode, day)] with { MorningRows = [] }).ToArray(), []), prior);
    }
    public static EsDailyGuardSnapshot? Guard(string mode, DateOnly date, Guid scope)
    {
        var month = new DateOnly(date.Year, date.Month, 1);
        if (!Folds.TryGetValue((mode, month.ToString("yyyy-MM", CultureInfo.InvariantCulture)), out var frozen)) return null;
        var firstRaw = History.Keys.Where(key => key.Mode == "Ticks").Min(key => key.Date);
        var days = History.Keys.Select(key => key.Date).Distinct().Where(day => day >= month.AddMonths(-6) && day < month).Order().ToArray();
        var sessions = days.Select(day => History.TryGetValue((mode, day), out var actual) ? actual
            : mode == "Ticks" && day < firstRaw && History.TryGetValue(("Bars", day), out var bars) ? bars
            : throw new InvalidDataException($"Historical source missing: {mode}/{day}")).ToArray();
        var source = new EsDailyHistoryDefinition(new(scope, mode == "Ticks" ? "RawWithInitialBarCalibration.v1" : "CompletedSecondBars.v1"), 1, sessions, []);
        var cutoffs = EsDailyHistoryCalculations.Guard(source, month, days);
        var actualValues = new[] { cutoffs.AtrQ40, cutoffs.EfficiencyQ40, cutoffs.VwapQ80, cutoffs.RthReturnQ80, cutoffs.DownsideQ60 };
        var expected = new[] { frozen.Number("ATR"), frozen.Number("Eff"), frozen.Number("VWAP"), frozen.Number("Open"), frozen.Number("Downside") };
        for (var i = 0; i < expected.Length; i++) if (Math.Abs(actualValues[i] - expected[i]) > 1e-10)
            throw new InvalidDataException($"Guard mismatch {mode}/{month}/{i}: {actualValues[i]:R} != {expected[i]:R}");
        return new() { ForecastMonth = month, CalculationEventId = Identity($"guard|{mode}|{month}"), HistoryFenceHash = new('a', 64),
            HistoryStart = month.AddMonths(-6), HistoryWaves = sessions.Where(s => s.Eligible).Sum(s => s.MorningRows.Length),
            AtrQ40 = actualValues[0], EfficiencyQ40 = actualValues[1], VwapQ80 = actualValues[2], RthReturnQ80 = actualValues[3], DownsideQ60 = actualValues[4],
            Reference = new(scope, 1, "OfflineCompatibilityGuard", new('a', 64)) };
    }
}

sealed record Plan(string Contract, string Output, Dictionary<string, bool> Calendar, bool Raw, bool Daily, string Key,
    string Mode, Dictionary<string, string>? Warmup, string? Csv, long SessionStartNs);

sealed class Volumes : IDisposable
{
    readonly StreamReader? csv;
    readonly BinaryReader? raw;
    readonly int column;
    public Volumes(Plan plan)
    {
        if (!plan.Raw) return;
        if (plan.Csv is not null)
        {
            csv = File.OpenText(plan.Csv); column = Array.IndexOf(csv.ReadLine()!.Split(','), "size");
            if (column < 0) throw new InvalidDataException("Raw CSV size column missing.");
        }
        else
        {
            raw = new(new FileStream(Archive.Volumes[plan.Contract], FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20));
            long lo = 0, hi = raw.BaseStream.Length / 16;
            while (lo < hi) { var mid = (lo + hi) / 2; raw.BaseStream.Position = mid * 16;
                if (raw.ReadInt64() < plan.SessionStartNs) lo = mid + 1; else hi = mid; }
            raw.BaseStream.Position = lo * 16;
        }
    }
    public long Read(long ns, int price)
    {
        if (csv is not null)
        {
            var line = csv.ReadLine() ?? throw new EndOfStreamException(); var span = line.AsSpan(); var field = 0;
            while (field++ < column) { var comma = span.IndexOf(','); if (comma < 0) throw new InvalidDataException("Raw size row truncated."); span = span[(comma + 1)..]; }
            var end = span.IndexOf(','); return long.Parse(end < 0 ? span : span[..end], CultureInfo.InvariantCulture);
        }
        if (raw is null) throw new InvalidOperationException();
        if (raw.ReadInt64() != ns || raw.ReadInt32() != price) throw new InvalidDataException("Original raw size/price alignment failed.");
        return raw.ReadUInt32();
    }
    public void Dispose() { csv?.Dispose(); raw?.Dispose(); }
}
