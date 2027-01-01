using TomasAI.IFM.Application.Backtesting.Control;
using Npgsql;

internal sealed partial class BacktestingResidentFinancialResources
{
    /// <summary>Fresh financial data only. Reuses the startup group account/namespace and
    /// resident connection owner; no NATS, Docker, actor, schema or configuration preparation.</summary>
    public async ValueTask<Dictionary<string, string?>> PrepareRunSnapshotAsync(
        BacktestingResidentRunContext run, CancellationToken token)
    {
        if (!initialized || setup is null) throw new InvalidOperationException("BACKTEST.RESOURCES.HOST_STARTUP_REQUIRED");
        await serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var group = residentInfrastructure ?? throw new InvalidOperationException("BACKTEST.RESOURCES.RESIDENT_INFRASTRUCTURE_REQUIRED");
            var seed = financialSeed ?? throw new InvalidOperationException("BACKTEST.RESOURCES.FROZEN_FINANCIAL_SEED_REQUIRED");
            if (run.RunId == Guid.Empty || run.Generation <= 0 || run.SourceEpoch == Guid.Empty || run.RunId == seed.Receipt.ConfigurationId)
                throw new InvalidDataException("BACKTEST.RESOURCES.FRESH_RUN_SNAPSHOT_IDENTITY_REQUIRED");
            var configuration = RunSnapshotConfiguration(residentConfigurationTemplates!, group, run.RunId);
            var name = "ifm_ram_" + run.RunId.ToString("N");
            var directory = Path.Combine(profile.PrivateRoot, run.RunId.ToString("N"));
            if (Directory.Exists(directory)) throw new InvalidDataException("BACKTEST.RESOURCES.FRESH_RUN_NAMESPACE_REQUIRED");
            EnsurePrivateDirectory(directory);
            WriteImmutable(Path.Combine(directory, "resource-intent.json"), new
            {
                Contract = "Backtesting.ResidentFinancialSnapshot.v1", run.RunId, run.Generation,
                Database = name, group.GroupId, NatsAccount = group.NatsPrincipal,
                RuntimePrincipal = profile.RuntimePrincipal, HostMarker,
                FinancialEffects = false, SharedNatsInfrastructure = true
            });
            // Startup already qualified and froze this exact clean seed. PostgreSQL enforces
            // template copyability; a copy failure leaves its intent owned and never rewrites it.
            await using (var db = Admin())
            {
                await db.OpenAsync(token).ConfigureAwait(false);
                await ExecuteAsync(db, $"CREATE DATABASE {Quote(name)} OWNER {Quote(profile.RuntimePrincipal)} TEMPLATE {Quote(seed.Database)}", token).ConfigureAwait(false);
                await ExecuteAsync(db, $"COMMENT ON DATABASE {Quote(name)} IS {Literal(HostMarker + "|" + run.RunId.ToString("N"))}", token).ConfigureAwait(false);
            }
            WriteImmutable(Path.Combine(directory, "resource-prepared.json"), new
            {
                Contract = "Backtesting.ResidentFinancialSnapshot.v1", run.RunId, run.Generation,
                Database = name, RuntimePrincipal = profile.RuntimePrincipal, HostMarker,
                group.GroupId, NatsAccount = group.NatsPrincipal, group.SubjectPrefix,
                NoPriorRunTradingStateReused = true, CopiedCleanFinancialSeed = true,
                SeedConfigurationId = seed.Receipt.ConfigurationId, FinancialSetupKey = seed.SetupKey,
                SharedNatsInfrastructure = true, NatsReloaded = false, ActorsStarted = false,
                RevokeNatsOnRunRetirement = false
            });
            return configuration;
        }
        finally { serial.Release(); }
    }

    internal static Dictionary<string, string?> RunSnapshotConfiguration(
        IReadOnlyDictionary<string, string?> templates, ResidentInfrastructure group, Guid runId)
    {
        if (runId == Guid.Empty) throw new ArgumentException("Fresh Run identity required.", nameof(runId));
        var values = templates.ToDictionary(p => p.Key,
            p => p.Value?.Replace("{RunId}", runId.ToString("N"), StringComparison.Ordinal), StringComparer.Ordinal);
        var database = new NpgsqlConnectionStringBuilder(values["Storage:PostgresConnection"]);
        if (database.Database != "ifm_ram_" + runId.ToString("N"))
            throw new InvalidDataException("BACKTEST.RESOURCES.FRESH_RUN_DATABASE_TARGET_REQUIRED");
        foreach (var pair in ResidentConfiguration(group)) values[pair.Key] = pair.Value;
        return values;
    }
}
