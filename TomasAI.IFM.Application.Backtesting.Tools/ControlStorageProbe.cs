using System.Data.Common;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using TomasAI.IFM.Application.Storage.BacktestingDb;
using TomasAI.IFM.Application.Storage.BacktestingDb.Schema;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.Storage.Postgres;
using TomasAI.IFM.Shared.Storage;

/// <summary>Actual DbContext/schema/constraint qualification. Every test receipt is rolled back; no workers or orders.</summary>
internal static class ControlStorageProbe
{
    public static async Task<int> RunAsync(string credentialsPath, string outputPath)
    {
        var credentials = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(credentialsPath))!;
        var checks = new List<string>();
        var status = "Failed";
        string? errorType = null;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var token = deadline.Token;
        string[] variables = ["DOTNET_ENVIRONMENT", "ASPNETCORE_ENVIRONMENT", "POSTGRES_BACKTEST_KEY"];
        var priorEnvironment = variables.ToDictionary(name => name, Environment.GetEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Backtesting");
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Backtesting");
            Environment.SetEnvironmentVariable("POSTGRES_BACKTEST_KEY", JsonSerializer.Serialize(new { userid = "ifm_backtest_control", password = credentials["pg-control"] }));
            var connectionString = new NpgsqlConnectionStringBuilder
            {
                Host = "127.0.0.1", Port = 15432, Database = "ifm_backtest_control", Timeout = 5, CommandTimeout = 5
            }.ConnectionString;
            var settings = new DbConnectionSettings().Add(BacktestingDbContext.ConnectionName, connectionString, "System.Data.Postgres");
            var context = new BacktestingDbContext(settings, NullLogger<DbProvider>.Instance);
            var schema = new BacktestingSchemaDb(settings, NullLogger<DbProvider>.Instance);
            await schema.CreateAllAsync().WaitAsync(token);
            if (await context.GetActiveRunAsync(token) is not null)
                throw new InvalidOperationException("An operational run already owns the control store; qualification cannot proceed.");
            checks.Add("ExplicitDedicatedDbContextAndSchemaReady");
            try { await schema.DropAllAsync().WaitAsync(token); throw new InvalidDataException("Control drop was allowed."); }
            catch (Exception error) when (SqlState(error) == PostgresErrorCodes.RaiseException) { }
            _ = await context.GetActiveRunAsync(token);
            checks.Add("ControlDropRefusedAndSchemaRetained");

            await using var connection = new NpgsqlConnection(PostgresObjectDataRepositoryConnection.ResolveHostConnectionString(connectionString));
            await connection.OpenAsync(token);
            await using var transaction = await connection.BeginTransactionAsync(token);
            var enlisted = new ProbeTransaction(connection, transaction);
            var previousCurrent = await context.GetCurrentRunAsync(token);
            var first = new BacktestingRun
            {
                Id = new(Guid.NewGuid()), OperationId = Guid.NewGuid(), Generation = 1, Revision = 1,
                Stage = BacktestingRunStage.Accepted, RequestSha256 = new('a', 64), TargetRegistrySha256 = new('b', 64),
                InfrastructureInstance = credentials["instance"], EvidenceSha256 = new('c', 64),
                Detail = "Rollback-only control storage qualification; no source event, worker or trading action."
                , PredecessorFenceRequired = true, PreviousRunId = previousCurrent?.Id.Value,
                PreviousTargetSha256 = previousCurrent?.TargetRegistrySha256 ?? ""
            };
            try
            {
                Require(await context.ProjectAsync(enlisted, first, token) == 1);
                Require(await context.AcceptCurrentRunAsync(enlisted, first with { PreviousRunId = Guid.NewGuid(), PreviousTargetSha256 = new('e', 64) }, token) == 0);
                Require(await context.AcceptCurrentRunAsync(enlisted, first, token) == 1);
                Require(await context.AcceptCurrentRunAsync(enlisted, first, token) == 0);
                checks.Add("ExactTerminalPredecessorRequiredAndStaleAcceptanceCannotOverwriteCurrentPointer");
                Require(await context.GetRunAsync(first.Id, token) is null);
                Require((await context.GetCurrentRunAsync(token))?.Id == previousCurrent?.Id);
                checks.Add("UncommittedReceiptInvisibleToReadContext");
                checks.Add("UncommittedCurrentPointerInvisibleToReadContext");
                async Task Denied(BacktestingRun run)
                {
                    await transaction.SaveAsync("expected_denial", token);
                    try { await context.ProjectAsync(enlisted, run, token); throw new InvalidDataException("Expected uniqueness denial."); }
                    catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.UniqueViolation) { }
                    await transaction.RollbackAsync("expected_denial", token);
                }
                await Denied(first with { Id = new(Guid.NewGuid()), OperationId = Guid.NewGuid() });
                checks.Add("SecondActiveRunRejectedByPostgres");
                await Denied(first with { Id = new(Guid.NewGuid()), Stage = BacktestingRunStage.Completed });
                checks.Add("DuplicateOperationRejectedByPostgres");
                var secondRevision = first with { Revision = 2, Stage = BacktestingRunStage.Quiesced };
                Require(await context.ProjectAsync(enlisted, secondRevision, token) == 1);
                Require(await context.ProjectAsync(enlisted, first, token) == 0);
                Require(await context.ProjectAsync(enlisted, secondRevision with { Revision = 3, TargetRegistrySha256 = new('d', 64) }, token) == 0);
                checks.Add("NextRevisionAcceptedStaleRevisionAndChangedTargetsRejected");
            }
            finally { await transaction.RollbackAsync(CancellationToken.None); }
            Require(await context.GetRunAsync(first.Id, token) is null);
            Require(await context.GetOperationAsync(first.OperationId, token) is null);
            Require((await context.GetCurrentRunAsync(token))?.Id == previousCurrent?.Id);
            checks.Add("RolledBackCurrentPointerRetainsPreviousReceipt");
            checks.Add("QualificationRowsFullyRolledBack");
            status = "Passed";
        }
        catch (Exception error) { errorType = error.GetType().FullName; }
        finally { foreach (var variable in priorEnvironment) Environment.SetEnvironmentVariable(variable.Key, variable.Value); }
        var report = new { Status = status, InstanceId = credentials["instance"], Checks = checks, ErrorType = errorType,
            FinancialDataChanged = false, TradingWorkersStarted = false };
        var output = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        await File.WriteAllTextAsync(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(JsonSerializer.Serialize(report));
        return status == "Passed" ? 0 : 1;
    }

    static void Require(bool condition) { if (!condition) throw new InvalidDataException("Control storage assertion failed."); }
    static string? SqlState(Exception error) => error is PostgresException postgres ? postgres.SqlState :
        error.InnerException is { } inner ? SqlState(inner) : null;

    // Only a qualification transaction adapter. Production uses the event store's enlisted transaction.
    sealed class ProbeTransaction(NpgsqlConnection connection, NpgsqlTransaction transaction) : IEnlistedPostgresTransaction
    {
        public async Task<int> ExecuteAsync(string sql, object?[] parameters, CancellationToken cancellationToken, PostgresQueryTimeout? timeout = null)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            foreach (var value in parameters) PostgresValueBinding.AddParameter(command, value);
            return await command.ExecuteNonQueryAsync(cancellationToken);
        }
        public Task<object?> ScalarAsync(string sql, object?[] parameters, CancellationToken cancellationToken, PostgresQueryTimeout? timeout = null) =>
            throw new NotSupportedException("This storage probe exercises only the enlisted write surface.");
        public Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object?[] parameters, Func<DbDataReader, T> map, CancellationToken cancellationToken, PostgresQueryTimeout? timeout = null) =>
            throw new NotSupportedException("This storage probe exercises only the enlisted write surface.");
    }
}
