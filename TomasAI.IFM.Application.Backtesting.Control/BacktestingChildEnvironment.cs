using System.Diagnostics;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Mode children receive no inherited storage, broker, provider or
/// administrative credentials. Run credentials come only from the protected
/// runtime metadata; UI receives only its explicit HTTP capability-file path.</summary>
public static class BacktestingChildEnvironment
{
    public const string ChartQualificationSwitch = "IFM_BACKTEST_QUALIFICATION_DISABLE_CHARTS";
    /// <summary>Explicitly forwards this one nonsecret private measurement
    /// switch to an API worker, after removing every inherited Backtesting key.
    /// UI and market-data children do not receive it.</summary>
    public static void ApplyWorkerQualificationOptions(ProcessStartInfo start, Func<string, string?>? read = null)
    {
        var value = (read ?? Environment.GetEnvironmentVariable)(ChartQualificationSwitch);
        if (value is "0" or "1") start.Environment[ChartQualificationSwitch] = value;
    }
    public static void Sanitize(ProcessStartInfo start)
    {
        ArgumentNullException.ThrowIfNull(start);
        foreach (var name in start.Environment.Keys.ToArray())
            if (IsSensitive(name)) start.Environment.Remove(name);
    }
    public static bool IsSensitive(string name)
    {
        var key = name.ToUpperInvariant();
        if (key.Contains("POSTGRES", StringComparison.Ordinal) || key.Contains("SCYLLA", StringComparison.Ordinal)
            || key.Contains("NATS", StringComparison.Ordinal) || key.Contains("DATABENTO", StringComparison.Ordinal)
            || key.StartsWith("FMP_", StringComparison.Ordinal) || key.StartsWith("FRED_", StringComparison.Ordinal)
            || key.StartsWith("IBKR_", StringComparison.Ordinal) || key.StartsWith("INTERACTIVE_BROKERS_", StringComparison.Ordinal)
            || key.StartsWith("CASSANDRA_", StringComparison.Ordinal) || key.StartsWith("CONNECTIONSTRINGS__", StringComparison.Ordinal)
            || key.StartsWith("IFM_BACKTEST_", StringComparison.Ordinal) || key.StartsWith("IFM_STACK_HANDOFF_", StringComparison.Ordinal)
            || key is "DATABASE_URL" or "PGPASSWORD" or "PGUSER" or "PGPASSFILE" or "PGSERVICE") return true;
        if (key.StartsWith("IFM_", StringComparison.Ordinal) && new[] { "CONTROL", "RESET", "ADMIN", "CREDENTIAL", "SECRET", "PASSWORD", "TOKEN", "AUTH" }
            .Any(part => key.Contains(part, StringComparison.Ordinal))) return true;
        // Preserve ordinary OS paths and .NET diagnostic/profiler settings.
        // Secret-shaped unrelated provider credentials still must not leak.
        return key.EndsWith("_TOKEN", StringComparison.Ordinal) || key.EndsWith("_PASSWORD", StringComparison.Ordinal)
            || key.EndsWith("_SECRET", StringComparison.Ordinal) || key.EndsWith("_KEY", StringComparison.Ordinal)
            || key.EndsWith("_ACCESS_KEY_ID", StringComparison.Ordinal) || key.EndsWith("_CREDENTIALS", StringComparison.Ordinal)
            || key.EndsWith("_CONNECTION_STRING", StringComparison.Ordinal) || key.Contains("__CONNECTIONSTRING", StringComparison.Ordinal)
            || key.Contains("__PASSWORD", StringComparison.Ordinal) || key.Contains("__SECRET", StringComparison.Ordinal)
            || key.Contains("__APIKEY", StringComparison.Ordinal) || key.Contains("__API_KEY", StringComparison.Ordinal);
    }
}
