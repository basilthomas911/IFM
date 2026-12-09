using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Storage.BacktestingDb;

/// <summary>Writes operational projections on the owning actor's event transaction.</summary>
public interface IBacktestingDbWriteContext
{
    /// <summary>Gets the configured provider for transaction identity checks.</summary>
    string ProviderName { get; }
    /// <summary>Gets the configured connection for transaction enlistment validation.</summary>
    string ConnectionString { get; }
    /// <summary>Writes on the caller's source-event transaction; never commits or resets a store.</summary>
    /// <param name="transaction">Caller-owned control transaction.</param>
    /// <param name="run">Accepted complete receipt.</param>
    /// <param name="token">Physical cancellation.</param>
    /// <returns>The number of revision-fenced rows written.</returns>
    Task<int> ProjectAsync(IEnlistedPostgresTransaction transaction, BacktestingRun run, CancellationToken token);
    /// <summary>Updates the current operational pointer on the caller's event/projection transaction.</summary>
    /// <param name="transaction">Caller-owned control event transaction.</param>
    /// <param name="id">Committed run identity to reference.</param>
    /// <param name="token">Physical cancellation.</param>
    /// <returns>The number of pointer rows written.</returns>
    Task<int> PointCurrentRunAsync(IEnlistedPostgresTransaction transaction, BacktestingRunId id, CancellationToken token);
    /// <summary>Accepts the new pointer only when its frozen terminal predecessor
    /// still owns the slot, on the same source/projection transaction.</summary>
    /// <param name="transaction">Caller-owned control event transaction.</param>
    /// <param name="run">Accepted run and its frozen predecessor identity.</param>
    /// <param name="token">Physical cancellation.</param>
    /// <returns>The number of pointer rows accepted by the predecessor fence.</returns>
    Task<int> AcceptCurrentRunAsync(IEnlistedPostgresTransaction transaction, BacktestingRun run, CancellationToken token);
}
