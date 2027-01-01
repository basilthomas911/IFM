using System.Text.Json;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;

internal sealed partial class BacktestingResidentFinancialResources
{
    sealed record FinancialSeedFile(string Contract, string SetupKey, Guid SeedRunId,
        string Database, string HostMarker, string RuntimePrincipal,
        BacktestingPreparedFinancialSeedReceipt Receipt);
    FinancialSeedFile? financialSeed;

    string SeedDirectory(string key)
    {
        if (key.Length != 64 || !key.All(char.IsAsciiHexDigitLower))
            throw new InvalidDataException("BACKTEST.FINANCIAL.SEED_KEY_REQUIRED");
        return Path.Combine(profile.PrivateRoot, "financial-seeds", key);
    }

    public async Task<BacktestingPreparedFinancialSeedReceipt?> ReadFinancialSeedAsync(string key, CancellationToken token)
    {
        if (!initialized || setup is null) throw new InvalidOperationException("BACKTEST.RESOURCES.HOST_STARTUP_REQUIRED");
        var directory = SeedDirectory(key);
        if (!Directory.Exists(directory)) return null;
        var path = Path.Combine(directory, "clean-seed.json");
        if (!File.Exists(path)) throw new InvalidOperationException("BACKTEST.FINANCIAL.SEED_PREPARATION_INCOMPLETE_RECOVERY_PENDING");
        var saved = Read<FinancialSeedFile>(path);
        if (saved.Contract != "Backtesting.CleanFinancialSeed.v1" || saved.SetupKey != key ||
            saved.HostMarker != HostMarker || saved.RuntimePrincipal != profile.RuntimePrincipal ||
            saved.Database != "ifm_ram_" + saved.SeedRunId.ToString("N"))
            throw new InvalidDataException("BACKTEST.FINANCIAL.SEED_OWNERSHIP_MISMATCH");
        saved.Receipt.Require(setup);
        await RequireSeedDatabaseAsync(saved, true, token).ConfigureAwait(false);
        financialSeed = saved;
        return saved.Receipt;
    }

    public Task BeginFinancialSeedAsync(string key, Guid seedRunId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (seedRunId == Guid.Empty || financialSeed is not null)
            throw new InvalidOperationException("BACKTEST.FINANCIAL.FRESH_SEED_PREPARATION_REQUIRED");
        var directory = SeedDirectory(key);
        if (Directory.Exists(directory)) throw new InvalidOperationException("BACKTEST.FINANCIAL.SEED_INTENT_ALREADY_EXISTS");
        EnsurePrivateDirectory(directory);
        WriteImmutable(Path.Combine(directory, "preparation-intent.json"), new
        {
            Contract = "Backtesting.FinancialSeedPreparation.v1", FinancialSetupKey = key,
            SeedRunId = seedRunId, HostMarker, Database = "ifm_ram_" + seedRunId.ToString("N"),
            StrategyExecutionStarted = false, FullCrashRecoveryQualified = false
        });
        return Task.CompletedTask;
    }

    public async Task SealFinancialSeedAsync(string key, Guid seedRunId,
        BacktestingPreparedFinancialSeedReceipt receipt, CancellationToken token)
    {
        if (setup is null) throw new InvalidOperationException("BACKTEST.RESOURCES.HOST_STARTUP_REQUIRED");
        receipt.Require(setup);
        if (receipt.ConfigurationId != seedRunId || receipt.FinancialSetupKey != key)
            throw new InvalidDataException("BACKTEST.FINANCIAL.SEED_RECEIPT_IDENTITY_MISMATCH");
        var database = "ifm_ram_" + seedRunId.ToString("N");
        var saved = new FinancialSeedFile("Backtesting.CleanFinancialSeed.v1", key, seedRunId,
            database, HostMarker, profile.RuntimePrincipal, receipt);
        // Worker has joined all financial owners and proven the clean state before returning.
        // Only infrastructure metadata changes below; no ledger value is edited or synthesized.
        await using var db = Admin();
        await db.OpenAsync(token).ConfigureAwait(false);
        await using (var check = new NpgsqlCommand("SELECT pg_get_userbyid(datdba), shobj_description(oid,'pg_database') FROM pg_database WHERE datname=$1", db))
        {
            check.Parameters.AddWithValue(database);
            await using var row = await check.ExecuteReaderAsync(token).ConfigureAwait(false);
            if (!await row.ReadAsync(token).ConfigureAwait(false) || row.GetString(0) != profile.RuntimePrincipal ||
                row.GetString(1) != HostMarker + "|" + seedRunId.ToString("N"))
                throw new InvalidDataException("BACKTEST.FINANCIAL.SEED_DATABASE_NOT_OWNED");
        }
        await using (var check = new NpgsqlCommand("SELECT count(*) FROM pg_stat_activity WHERE datname=$1 AND (state IS DISTINCT FROM 'idle' OR usename<>$2)", db))
        {
            check.Parameters.AddWithValue(database); check.Parameters.AddWithValue(profile.RuntimePrincipal);
            if ((long)(await check.ExecuteScalarAsync(token).ConfigureAwait(false))! != 0)
                throw new InvalidOperationException("BACKTEST.FINANCIAL.SEED_WRITERS_NOT_JOINED");
        }
        await ExecuteAsync(db, $"ALTER DATABASE {Quote(database)} ALLOW_CONNECTIONS false", token).ConfigureAwait(false);
        // Dispose closed, idle connection-pool sessions belonging only to this exact new seed.
        await using (var idle = new NpgsqlCommand("SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname=$1 AND usename=$2 AND state='idle'", db))
        {
            idle.Parameters.AddWithValue(database); idle.Parameters.AddWithValue(profile.RuntimePrincipal);
            await idle.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        }
        await ExecuteAsync(db, $"COMMENT ON DATABASE {Quote(database)} IS {Literal(SeedMarker(saved))}", token).ConfigureAwait(false);
        await RequireSeedDatabaseAsync(saved, true, token).ConfigureAwait(false);
        WriteImmutable(Path.Combine(SeedDirectory(key), "clean-seed.json"), saved);
        financialSeed = saved;
    }

    public void UseFinancialSeed(BacktestingPreparedFinancialSeedReceipt receipt)
    {
        if (financialSeed?.Receipt != receipt)
            throw new InvalidDataException("BACKTEST.FINANCIAL.FROZEN_SEED_REQUIRED");
    }

    string SeedMarker(FinancialSeedFile seed) => HostMarker + "|financial-seed|" + seed.SetupKey + "|" + seed.SeedRunId.ToString("N");

    async Task RequireSeedDatabaseAsync(FinancialSeedFile seed, bool frozen, CancellationToken token)
    {
        await using var db = Admin(); await db.OpenAsync(token).ConfigureAwait(false);
        await using var check = new NpgsqlCommand("SELECT datallowconn, pg_get_userbyid(datdba), shobj_description(oid,'pg_database'), (SELECT count(*) FROM pg_stat_activity WHERE datname=$1) FROM pg_database WHERE datname=$1", db);
        check.Parameters.AddWithValue(seed.Database);
        await using var row = await check.ExecuteReaderAsync(token).ConfigureAwait(false);
        if (!await row.ReadAsync(token).ConfigureAwait(false) || row.GetBoolean(0) == frozen ||
            row.GetString(1) != profile.RuntimePrincipal || row.GetString(2) != SeedMarker(seed) || row.GetInt64(3) != 0)
            throw new InvalidDataException("BACKTEST.FINANCIAL.IMMUTABLE_CLEAN_SEED_REQUIRED");
    }
}
