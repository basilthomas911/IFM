using Npgsql;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Explicit installation operation. Loading, selecting and Run never invoke this method.</summary>
public static class BacktestingPreparedStoreSchema
{
    public const string Database = "ifm_backtest_control";
    public const string Schema = "backtesting_setup";
    internal const string InstallSql = """
        CREATE SCHEMA IF NOT EXISTS backtesting_setup;
        CREATE TABLE IF NOT EXISTS backtesting_setup.backtesting_prepared_data (
          payload_sha256 text PRIMARY KEY CHECK (payload_sha256 ~ '^[0-9a-f]{64}$'),
          contract_version integer NOT NULL CHECK (contract_version > 0),
          session_date date NOT NULL,
          payload bytea NOT NULL CHECK (octet_length(payload) BETWEEN 1 AND 134217728)
        );
        CREATE TABLE IF NOT EXISTS backtesting_setup.backtesting_configuration (
          profile_id uuid NOT NULL,
          saved_revision bigint NOT NULL CHECK (saved_revision > 0),
          profile_name text NOT NULL CHECK (length(profile_name) BETWEEN 1 AND 256),
          start_date date NOT NULL,
          end_date date NOT NULL CHECK (end_date >= start_date),
          contract_version integer NOT NULL CHECK (contract_version > 0),
          document jsonb NOT NULL CHECK (jsonb_typeof(document) = 'object' AND octet_length(document::text) <= 1048576),
          is_selected boolean NOT NULL DEFAULT false,
          selection_version bigint NOT NULL DEFAULT 0 CHECK (selection_version >= 0),
          selected_session date NOT NULL CHECK (selected_session BETWEEN start_date AND end_date),
          selected_strategies text[] NOT NULL CHECK (cardinality(selected_strategies) BETWEEN 1 AND 4),
          PRIMARY KEY (profile_id, saved_revision)
        );
        CREATE UNIQUE INDEX IF NOT EXISTS backtesting_configuration_one_selected
          ON backtesting_setup.backtesting_configuration ((true)) WHERE is_selected;
        """;

    public static async Task InstallAsync(NpgsqlDataSource dataSource, CancellationToken token = default)
    {
        RequireDedicatedDatabase(dataSource);
        await using var connection = await dataSource.OpenConnectionAsync(token).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(token).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(InstallSql, connection, transaction);
        await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        // Explicit cold installation only: preserve every saved payload and its commitment.
        // Refuse unknown constraints rather than silently replacing an unrelated schema rule.
        string definition;
        bool validated;
        await using (var inspect = new NpgsqlCommand("SELECT pg_get_constraintdef(oid),convalidated FROM pg_constraint WHERE conrelid='backtesting_setup.backtesting_prepared_data'::regclass AND conname='backtesting_prepared_data_payload_check' AND contype='c'", connection, transaction))
        await using (var reader = await inspect.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(token).ConfigureAwait(false))
                throw new InvalidDataException("BACKTEST.SETUP.PAYLOAD_CONSTRAINT_REQUIRED");
            definition = reader.GetString(0);
            validated = reader.GetBoolean(1);
            if (await reader.ReadAsync(token).ConfigureAwait(false))
                throw new InvalidDataException("BACKTEST.SETUP.PAYLOAD_CONSTRAINT_AMBIGUOUS");
        }
        if (RequiresCapacityUpgrade(definition, validated))
        {
            await using var upgrade = new NpgsqlCommand("ALTER TABLE backtesting_setup.backtesting_prepared_data DROP CONSTRAINT backtesting_prepared_data_payload_check, ADD CONSTRAINT backtesting_prepared_data_payload_check CHECK (octet_length(payload) BETWEEN 1 AND 134217728)", connection, transaction);
            await upgrade.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        }
        await transaction.CommitAsync(token).ConfigureAwait(false);
    }

    internal static bool RequiresCapacityUpgrade(string definition, bool validated)
    {
        var normalized = string.Concat(definition.Where(c => !char.IsWhiteSpace(c) && c is not '(' and not ')'));
        if (validated && normalized.Equals("CHECKoctet_lengthpayload>=1ANDoctet_lengthpayload<=67108864", StringComparison.OrdinalIgnoreCase)) return true;
        if (validated && normalized.Equals("CHECKoctet_lengthpayload>=1ANDoctet_lengthpayload<=" + BacktestingPreparedLimits.MaximumSupportedPreparedBytes, StringComparison.OrdinalIgnoreCase)) return false;
        throw new InvalidDataException("BACKTEST.SETUP.PAYLOAD_CONSTRAINT_UNRECOGNIZED");
    }

    internal static void RequireDedicatedDatabase(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        if (new NpgsqlConnectionStringBuilder(dataSource.ConnectionString).Database != Database)
            throw new InvalidOperationException("BACKTEST.SETUP.DEDICATED_CONTROL_DATABASE_REQUIRED");
    }
}
