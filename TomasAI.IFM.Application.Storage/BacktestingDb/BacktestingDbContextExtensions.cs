using MessagePack;
using Npgsql;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Framework.Storage;

namespace TomasAI.IFM.Application.Storage.BacktestingDb;

internal static class BacktestingDbContextExtensions
{
    extension(IDbConnectionSettings settings)
    {
        internal IDbConnectionSetting BacktestingControlConnection() => settings.BacktestingControlConnection(Environment.GetEnvironmentVariable);

        internal IDbConnectionSetting BacktestingControlConnection(Func<string, string?> environment)
        {
            var setting = settings[BacktestingDbContext.ConnectionName];
            if (setting is null || setting.ProviderName != "System.Data.Postgres")
                throw new InvalidOperationException("BACKTEST.CONTROL.EXPLICIT_POSTGRES_CONNECTION_REQUIRED");
            var parsed = new NpgsqlConnectionStringBuilder(setting.ConnectionString);
            if (parsed.Host != "127.0.0.1" || parsed.Port != 15432 || parsed.Database != "ifm_backtest_control" ||
                !string.IsNullOrEmpty(parsed.Username) || !string.IsNullOrEmpty(parsed.Password))
                throw new InvalidOperationException("BACKTEST.CONTROL.DEDICATED_IDENTITY_REQUIRED");
            var identity = DatabaseCredentialIdentity.Postgres(environment);
            if (identity.RuntimeEnvironment != "Backtesting" || identity.UserId != "ifm_backtest_control")
                throw new InvalidOperationException("BACKTEST.CONTROL.DEDICATED_CREDENTIAL_SCOPE_REQUIRED");
            return setting;
        }
    }

    extension(IEnlistedPostgresTransaction transaction)
    {
        internal Task<int> ProjectBacktestingRunAsync(BacktestingRun run, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(transaction);
            object?[] parameters = [run.Id.Value, run.OperationId, run.Generation, run.Revision, run.Stage.ToString(), run.RequestSha256,
                run.InfrastructureInstance, run.TargetRegistrySha256, MessagePackSerializer.Serialize(run, cancellationToken: token), run.EvidenceSha256];
            return transaction.ExecuteAsync(BacktestingDbSql.Upsert, parameters, token);
        }
    }
}
