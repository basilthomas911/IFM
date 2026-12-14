using System.Security.Cryptography;
using System.Text.Json;

namespace TomasAI.IFM.Application.Backtesting.Research.Runner;

public sealed record ResearchInputFile(string Path, string Sha256, string Contract, string Format,
    ResearchSession[] Sessions, Dictionary<string, ResearchWarmup>? Warmup = null);
public sealed record ResearchSession(DateOnly Date, bool Eligible, bool EarlyClose = false, long ExpectedRows = 0);
public sealed record ResearchWarmup(string Path, string Sha256);
public sealed record ResearchCalendarReference(string Path, string Sha256);

/// <summary>Supported file contract; contains no saved wave outcomes, future guard cutoffs or application credentials.</summary>
public sealed record ResearchConfiguration
{
    public int Version { get; init; } = 1;
    public string StrategyBundle { get; init; } = "ES.Daily.ThreePolicies.FailureConditioned.v1";
    public string DetectorPolicy { get; init; } = "ES.ITI.OriginalAsymmetric.v1";
    public DateOnly StartDate { get; init; }
    public DateOnly EndDateInclusive { get; init; }
    public DateOnly CalibrationStartDate { get; init; }
    public decimal InitialCapitalUsd { get; init; } = 50000;
    public int Contracts { get; init; } = 1;
    public int SlippageTicksPerSide { get; init; } = 1;
    public string SlippageTreatment { get; init; } = "InFillPrice";
    public decimal CommissionPerSideUsd { get; init; } = 2.24m;
    public ResearchCommissionChange[] CommissionSchedule { get; init; } = [];
    public ResearchInputFile[] Files { get; init; } = [];
    public ResearchSession[] ExpectedSessions { get; init; } = [];
    public ResearchCalendarReference? MarketCalendar { get; init; }
    public string SourceLineage { get; init; } = "RawWithInitialBarCalibration.v1";
    public int MaximumChartPoints { get; init; } = 2048;
    public bool AllowIncompleteScoredDays { get; init; }

    public decimal Commission(DateOnly date) => CommissionSchedule.Where(x => x.FromDate <= date)
        .OrderBy(x => x.FromDate).LastOrDefault()?.PerSideUsd ?? CommissionPerSideUsd;

    public void Validate()
    {
        if (Version != 1 || StrategyBundle != "ES.Daily.ThreePolicies.FailureConditioned.v1"
            || DetectorPolicy != "ES.ITI.OriginalAsymmetric.v1" || StartDate == default || EndDateInclusive < StartDate
            || CalibrationStartDate == default || CalibrationStartDate > new DateOnly(StartDate.Year, StartDate.Month, 1).AddMonths(-6)
            || InitialCapitalUsd <= 0 || Contracts <= 0 || Contracts > 1000 || SlippageTicksPerSide < 0
            || CommissionPerSideUsd < 0 || CommissionSchedule.Any(x => x.PerSideUsd < 0)
            || CommissionSchedule.Select(x => x.FromDate).Distinct().Count() != CommissionSchedule.Length
            || SlippageTreatment is not ("InFillPrice" or "SeparateCost")
            || SourceLineage is not ("RawWithInitialBarCalibration.v1" or "CompletedSecondBars.v1")
            || MaximumChartPoints is < 64 or > 65536 || Files.Length == 0 || ExpectedSessions.Length == 0)
            throw new InvalidDataException("RESEARCH.CONFIGURATION_INVALID");
        var dates = new HashSet<DateOnly>();
        if (MarketCalendar is { } calendar && (!System.IO.Path.IsPathFullyQualified(calendar.Path)
            || calendar.Sha256.Length != 64 || !calendar.Sha256.All(Uri.IsHexDigit)))
            throw new InvalidDataException("RESEARCH.MARKET_CALENDAR_REFERENCE_INVALID");
        foreach (var file in Files)
        {
            if (!System.IO.Path.IsPathFullyQualified(file.Path) || file.Sha256.Length != 64
                || !file.Sha256.All(Uri.IsHexDigit) || file.Contract.Length != 10 || !file.Contract.StartsWith("ES", StringComparison.Ordinal)
                || file.Format is not ("EsTrades16.v1" or "EsSecondBars32.v1") || file.Sessions.Length == 0)
                throw new InvalidDataException("RESEARCH.INPUT_INVALID");
            foreach (var session in file.Sessions)
            {
                if (!dates.Add(session.Date)) throw new InvalidDataException("RESEARCH.DUPLICATE_SESSION");
                if (session.Eligible && session.ExpectedRows <= 0) throw new InvalidDataException("RESEARCH.ELIGIBLE_SESSION_COUNT_MISSING");
            }
        }
        if (ExpectedSessions.Select(s => s.Date).Distinct().Count() != ExpectedSessions.Length
            || !ExpectedSessions.OrderBy(s => s.Date).SequenceEqual(Files.SelectMany(f => f.Sessions).OrderBy(s => s.Date)))
            throw new InvalidDataException("RESEARCH.EXPECTED_CALENDAR_SOURCE_MISMATCH");
        var lastMonth = new DateOnly(EndDateInclusive.Year, EndDateInclusive.Month, 1);
        for (var month = new DateOnly(StartDate.Year, StartDate.Month, 1).AddMonths(-6); month <= lastMonth; month = month.AddMonths(1))
            if (!ExpectedSessions.Any(s => s.Date >= month && s.Date < month.AddMonths(1)))
                throw new InvalidDataException("RESEARCH.CALENDAR_MONTH_COVERAGE_MISSING");
        var scored = dates.Where(d => d >= StartDate && d <= EndDateInclusive).ToArray();
        if (scored.Length == 0 || !dates.Any(d => d <= CalibrationStartDate.AddDays(7)))
            throw new InvalidDataException("RESEARCH.CALIBRATION_OR_SCORED_RANGE_MISSING");
    }

    public static void VerifyFile(string path, string expected)
    {
        using var input = OpenVerified(path, expected);
    }
    public static FileStream OpenVerified(string path, string expected)
    {
        var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        try
        {
            if (!Convert.ToHexStringLower(SHA256.HashData(input)).Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("RESEARCH.INPUT_HASH_MISMATCH: " + path);
            input.Position = 0;
            return input;
        }
        catch { input.Dispose(); throw; }
    }
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };
}
public sealed record ResearchCommissionChange(DateOnly FromDate, decimal PerSideUsd);
