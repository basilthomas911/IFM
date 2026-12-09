using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.BacktestingDb;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Events.Domain;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Persistence;

/// <summary>Owns source/projection atomicity; Storage performs only enlisted database operations.</summary>
internal static class BacktestingRunAtomicPersistence
{
    internal static async Task<DomainEventCollection> Save<TState>(IEventSourceActorState<TState> state, ICommand command,
        IEventSourceActorDbContext source, IBacktestingDbWriteContext writer, IPostgresEventTransaction transactions,
        CancellationToken token) where TState : IActorState
    {
        if (source.ProviderName != "System.Data.Postgres" || writer.ProviderName != "System.Data.Postgres" ||
            PostgresDatabaseIdentity.Parse(source.ConnectionString) != PostgresDatabaseIdentity.Parse(writer.ConnectionString))
            throw new InvalidOperationException("BACKTEST.CONTROL.SOURCE_AND_PROJECTION_IDENTITY_MISMATCH");
        var pending = new DomainEventCollection(state.Events);
        if (pending.Count == 0) return pending;
        await transactions.ExecuteAsync(async (transaction, cancellation) =>
        {
            var version = state.CommittedStreamVersion;
            foreach (var domainEvent in pending)
            {
                var snapshot = Snapshot(domainEvent);
                await transaction.AppendAsync(new EnlistedEventAppend(command.StreamId, command.CommandId, domainEvent, version++), cancellation).ConfigureAwait(false);
                if (await writer.ProjectAsync(transaction, snapshot, cancellation).ConfigureAwait(false) != 1)
                    throw new InvalidOperationException("BACKTEST.CONTROL.PROJECTION_REVISION_CONFLICT");
                var pointed = domainEvent is SystemAdminBacktestingRunAcceptedEvent && snapshot.PredecessorFenceRequired
                    ? await writer.AcceptCurrentRunAsync(transaction, snapshot, cancellation).ConfigureAwait(false)
                    : await writer.PointCurrentRunAsync(transaction, snapshot.Id, cancellation).ConfigureAwait(false);
                if (pointed != 1)
                    throw new InvalidOperationException("BACKTEST.CONTROL.CURRENT_POINTER_CONFLICT");
            }
            return true;
        }, token).ConfigureAwait(false);
        state.AcceptChanges();
        return pending;
    }

    static BacktestingRun Snapshot(IEvent source) => (source switch
    {
        SystemAdminBacktestingRunAcceptedEvent value => value.Run,
        SystemAdminBacktestingRunQuiescenceRecordedEvent value => value.Run,
        SystemAdminBacktestingRunResetRecordedEvent value => value.Run,
        SystemAdminBacktestingRunPreparationRecordedEvent value => value.Run,
        SystemAdminBacktestingRunReplayStartedEvent value => value.Run,
        SystemAdminBacktestingRunStopRequestedEvent value => value.Run,
        SystemAdminBacktestingRunStoppedEvent value => value.Run,
        SystemAdminBacktestingRunCompletedEvent value => value.Run,
        SystemAdminBacktestingRunFailedEvent value => value.Run,
        _ => null
    }) ?? throw new InvalidDataException("BACKTEST.CONTROL.COMMITTED_SNAPSHOT_REQUIRED");
}
