using TomasAI.IFM.Application.Storage.BacktestingDb;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Queries;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Query;

/// <summary>Reads only committed control projections; never consults mutable actor state.</summary>
public static class GetSystemAdminBacktestingStatus
{
    extension(GetSystemAdminBacktestingStatusQuery query)
    {
        public async ValueTask<ServiceResult<BacktestingControlStatus>> ExecuteAsync(IBacktestingDbReadContext store, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(query);
            ArgumentNullException.ThrowIfNull(store);
            // Old technical receipts may precede the additive pointer table. An
            // active receipt remains visible; never infer chronology from clocks.
            var current = await store.GetCurrentRunAsync(token).ConfigureAwait(false)
                ?? await store.GetActiveRunAsync(token).ConfigureAwait(false);
            return new ServiceOk<BacktestingControlStatus>(new(current is { IsTerminal: false } ? current : null, current));
        }
    }
}
