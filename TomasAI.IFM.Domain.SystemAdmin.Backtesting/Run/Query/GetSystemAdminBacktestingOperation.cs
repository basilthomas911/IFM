using TomasAI.IFM.Application.Storage.BacktestingDb;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Queries;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Query;

/// <summary>Reads only committed control projections; never consults mutable actor state.</summary>
public static class GetSystemAdminBacktestingOperation
{
    extension(GetSystemAdminBacktestingOperationQuery query)
    {
        public async ValueTask<ServiceResult<BacktestingRun>> ExecuteAsync(IBacktestingDbReadContext store, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(query);
            ArgumentNullException.ThrowIfNull(store);
        if (query.OperationId == Guid.Empty) return new ServiceFailed<BacktestingRun>(400, "BACKTEST.OPERATION.IDENTITY_INVALID");
        var value = await store.GetOperationAsync(query.OperationId, token).ConfigureAwait(false);
        return value is null ? new ServiceFailed<BacktestingRun>(404, "BACKTEST.OPERATION.NOT_FOUND") : new ServiceOk<BacktestingRun>(value);
        }
    }
}
