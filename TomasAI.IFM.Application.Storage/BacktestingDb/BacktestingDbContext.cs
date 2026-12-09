using MessagePack;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Storage.BacktestingDb;

/// <summary>Control receipts only. Explicit registration prevents Development from discovering this repository.</summary>
/// <param name="settings">Explicit dedicated control-store connection.</param>
/// <param name="logger">Storage diagnostics.</param>
[ExplicitRepositoryRegistration]
public sealed class BacktestingDbContext(IDbConnectionSettings settings, ILogger<DbProvider> logger)
    : ObjectDataRepository<BacktestingDbContext>(settings.BacktestingControlConnection(), logger), IBacktestingDbContext
{
    public const string ConnectionName = "BacktestingControlDbConnection";
    /// <inheritdoc/>
    public override BacktestingDbContext Database => this;
    /// <inheritdoc/>
    public IBacktestingDbReadContext DbReader => this;
    /// <inheritdoc/>
    public IBacktestingDbWriteContext DbWriter => this;
    internal static BacktestingRun MapToRun(IObjectDataRecord row) => MessagePackSerializer.Deserialize<BacktestingRun>(row.GetBytes(0));

    /// <inheritdoc/>
    public async ValueTask<BacktestingRun?> GetRunAsync(BacktestingRunId id, CancellationToken token = default) =>
        await Use("Backtesting.Run", BacktestingDbSql.Run)
            .SetParameters(new BacktestingDbParameters([id.Value]))
            .ExecuteSingleAsync(MapToRun, token)
            .ConfigureAwait(false);
    /// <inheritdoc/>
    public async ValueTask<BacktestingRun?> GetOperationAsync(Guid operationId, CancellationToken token = default) =>
        await Use("Backtesting.Operation", BacktestingDbSql.Operation)
            .SetParameters(new BacktestingDbParameters([operationId]))
            .ExecuteSingleAsync(MapToRun, token)
            .ConfigureAwait(false);
    /// <inheritdoc/>
    public async ValueTask<BacktestingRun?> GetActiveRunAsync(CancellationToken token = default) =>
        await Use("Backtesting.Active", BacktestingDbSql.Active)
            .ExecuteSingleAsync(MapToRun, token)
            .ConfigureAwait(false);
    /// <inheritdoc/>
    public Task<int> ProjectAsync(IEnlistedPostgresTransaction transaction, BacktestingRun run, CancellationToken token) =>
        transaction.ProjectBacktestingRunAsync(run, token);
    /// <inheritdoc/>
    public Task<int> PointCurrentRunAsync(IEnlistedPostgresTransaction transaction, BacktestingRunId id, CancellationToken token) =>
        transaction.ExecuteAsync(BacktestingDbSql.PointCurrent, [id.Value], token);
    /// <inheritdoc/>
    public Task<int> AcceptCurrentRunAsync(IEnlistedPostgresTransaction transaction, BacktestingRun run, CancellationToken token) =>
        transaction.ExecuteAsync(BacktestingDbSql.AcceptCurrent, [run.Id.Value, run.PreviousRunId, run.PreviousTargetSha256], token);
    /// <inheritdoc/>
    public async ValueTask<BacktestingRun?> GetCurrentRunAsync(CancellationToken token = default) =>
        await Use("Backtesting.Current", BacktestingDbSql.Current)
            .ExecuteSingleAsync(MapToRun, token)
            .ConfigureAwait(false);
}
