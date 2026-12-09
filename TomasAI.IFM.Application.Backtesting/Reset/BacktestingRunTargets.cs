using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Backtesting.Replay;

namespace TomasAI.IFM.Application.Backtesting.Reset;

/// <summary>
/// Closed reset catalog for one run generation. It never imports application connection
/// defaults, arbitrary database names or a caller-supplied reset path.
/// </summary>
public sealed class BacktestingRunTargets
{
    public ReplayGeneration Identity { get; }
    public string InfrastructureInstance { get; }
    public string PostgresDatabase { get; }
    public string ScyllaKeyspace { get; }
    public string RuntimePrincipal { get; }
    public string NatsAccount { get; }
    public string MutableDirectory { get; }

    public BacktestingRunTargets(ReplayGeneration identity, string infrastructureInstance, string stateRoot)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (infrastructureInstance is null || infrastructureInstance.Length != 32 ||
            infrastructureInstance.Any(character => !char.IsAsciiHexDigitLower(character)))
            throw new ArgumentException("A verified dedicated infrastructure identity is required.", nameof(infrastructureInstance));
        if (!Path.IsPathFullyQualified(stateRoot)) throw new ArgumentException("An absolute Backtesting state root is required.", nameof(stateRoot));
        Identity = identity;
        InfrastructureInstance = infrastructureInstance;
        // A bounded 128-bit suffix fits Scylla's 48-character limit even for Int64 generations.
        // The durable registry must bind these names to the complete identity before reset.
        var key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            infrastructureInstance + ":" + identity.RunId.ToString("N") + ":" + identity.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture))))[..32];
        PostgresDatabase = "ifm_backtest_" + key;
        ScyllaKeyspace = "ifm_ticks_bt_" + key;
        RuntimePrincipal = "ifm_bt_rt_" + key;
        NatsAccount = "BACKTEST_RUN_" + key;
        MutableDirectory = Path.GetFullPath(Path.Combine(stateRoot, "runs", key));
    }

    public void RequirePostgresTarget(string database)
    {
        if (!string.Equals(database, PostgresDatabase, StringComparison.Ordinal))
            throw new InvalidOperationException("BACKTEST.RESET.POSTGRES_TARGET_NOT_OWNED");
    }

    public void RequireScyllaTarget(string keyspace)
    {
        if (!string.Equals(keyspace, ScyllaKeyspace, StringComparison.Ordinal))
            throw new InvalidOperationException("BACKTEST.RESET.SCYLLA_TARGET_NOT_OWNED");
    }

    public void RequireNatsTarget(string account)
    {
        if (!string.Equals(account, NatsAccount, StringComparison.Ordinal))
            throw new InvalidOperationException("BACKTEST.RESET.NATS_TARGET_NOT_OWNED");
    }
}
