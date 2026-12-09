using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Storage.BacktestingDb;

/// <summary>Reads committed operational state outside reset-owned stores.</summary>
public interface IBacktestingDbReadContext
{
    /// <summary>Reads one run receipt.</summary>
    /// <param name="id">Run identity.</param>
    /// <param name="token">Physical cancellation.</param>
    /// <returns>The committed receipt, or null.</returns>
    ValueTask<BacktestingRun?> GetRunAsync(BacktestingRunId id, CancellationToken token = default);
    /// <summary>Resolves an operation's original accepted run.</summary>
    /// <param name="operationId">Stable client operation identity.</param>
    /// <param name="token">Physical cancellation.</param>
    /// <returns>The accepted run, or null.</returns>
    ValueTask<BacktestingRun?> GetOperationAsync(Guid operationId, CancellationToken token = default);
    /// <summary>Reads the single active run.</summary>
    /// <param name="token">Physical cancellation.</param>
    /// <returns>The active receipt, or null.</returns>
    ValueTask<BacktestingRun?> GetActiveRunAsync(CancellationToken token = default);
    /// <summary>Reads the current attempt, including its terminal receipt, from the atomic control pointer.</summary>
    /// <param name="token">Physical cancellation.</param>
    /// <returns>The current committed attempt, or null when none has been accepted.</returns>
    ValueTask<BacktestingRun?> GetCurrentRunAsync(CancellationToken token = default);
}
