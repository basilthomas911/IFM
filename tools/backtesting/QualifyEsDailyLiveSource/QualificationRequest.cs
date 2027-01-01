using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;

namespace IFM.Qualification.EsDailyLiveSource;

/// <summary>Cold, explicit recorded-data qualification. It cannot select a live or financial mode.</summary>
public sealed record QualificationRequest(string PayloadPath, string PayloadSha256, string OutputDirectory,
    int MaximumRows = 32768, int DeadlineMilliseconds = 120000, string ItiClock = "Bull",
    bool FinancialExecutionEnabled = false, string? OriginalPrefixCsvPath = null, EsDailyRuntimeImplementationCompatibility? ImplementationCompatibility = null)
{
    public void Validate()
    {
        if (FinancialExecutionEnabled) throw new InvalidDataException("IN04 qualification never enables financial execution.");
        if (OriginalPrefixCsvPath is not null && (!Path.IsPathFullyQualified(OriginalPrefixCsvPath) || !File.Exists(OriginalPrefixCsvPath) || new FileInfo(OriginalPrefixCsvPath).Length > 256 * 1024 * 1024))
            throw new InvalidDataException("A bounded existing absolute original prefix archive is required.");
        if (MaximumRows is < 1 or > 65536 || DeadlineMilliseconds is < 1000 or > 120000)
            throw new InvalidDataException("Finite source and physical-deadline bounds are required.");
        if (ItiClock is not ("Bull" or "Bear")) throw new InvalidDataException("An explicit existing source clock is required.");
        if (!Path.IsPathFullyQualified(PayloadPath) || !File.Exists(PayloadPath) ||
            !Path.IsPathFullyQualified(OutputDirectory) || Directory.Exists(OutputDirectory) || File.Exists(OutputDirectory))
            throw new InvalidDataException("Existing absolute input and fresh absolute evidence directory are required.");
        if (new FileInfo(PayloadPath).Length is <= 0 or > BacktestingPreparedLimits.MaximumSupportedPreparedBytes ||
            PayloadSha256.Length != 64 || PayloadSha256.Any(c => !Uri.IsHexDigit(c)))
            throw new InvalidDataException("A bounded pinned existing prepared payload is required.");
    }

    public static QualificationRequest Read(string path)
        => JsonSerializer.Deserialize<QualificationRequest>(File.ReadAllBytes(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("Qualification request is missing.");
}

public sealed class CaseFeedClock : TimeProvider
{
    long ns, originalSourceNs;
    public long Nanoseconds => Interlocked.Read(ref ns);
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(Nanoseconds / 100);
    public void Advance(long value)
    {
        if (value <= 0 || value < Interlocked.Read(ref originalSourceNs)) throw new InvalidDataException("Recorded source clock regressed.");
        // DateTime's100ns representation must not put publication before the exact raw observation.
        // Only the explicitly modeled CaseFeed publication clock is rounded up; original source ns stay intact.
        var rounded = checked((value + 99) / 100 * 100);
        Interlocked.Exchange(ref originalSourceNs, value);
        Interlocked.Exchange(ref ns, rounded);
    }
}
