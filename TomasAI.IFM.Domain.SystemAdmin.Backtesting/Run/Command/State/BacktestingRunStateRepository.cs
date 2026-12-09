using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.EventSourcing.Repository;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.BacktestingDb;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Persistence;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Actor;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Events.Domain;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.State;

/// <summary>Uses the control host's independently bound event store and durable projector, never a run reset store.</summary>
public sealed class BacktestingRunStateRepository(
    IEventSourceActorStateFactory factory, IEventSourceActorDbContext eventSource, IActorService actors,
    IEventProjector<SystemAdminBacktestingRunCommandActor> projector, ILogger<BacktestingRunStateRepository> logger,
    IBacktestingDbWriteContext writer, IPostgresEventTransaction transactions)
    : BaseEventSourceActorRepository(factory, eventSource, actors, logger),
      IEventSourceActorStateRepository<BacktestingRunCommandState>
{
    static readonly Type[] Checkpoints =
    [
        typeof(SystemAdminBacktestingRunAcceptedEvent), typeof(SystemAdminBacktestingRunQuiescenceRecordedEvent),
        typeof(SystemAdminBacktestingRunResetRecordedEvent), typeof(SystemAdminBacktestingRunPreparationRecordedEvent),
        typeof(SystemAdminBacktestingRunReplayStartedEvent), typeof(SystemAdminBacktestingRunStopRequestedEvent),
        typeof(SystemAdminBacktestingRunStoppedEvent), typeof(SystemAdminBacktestingRunCompletedEvent),
        typeof(SystemAdminBacktestingRunFailedEvent)
    ];

    public ValueTask<BacktestingRunCommandState> LoadStateAsync(ICommand command) => LoadStateAsync(command, CancellationToken.None);
    public async ValueTask<BacktestingRunCommandState> LoadStateAsync(ICommand command, CancellationToken token) =>
        await LoadStateFromLatestCheckpointAsync<BacktestingRunCommandState>(command, Checkpoints,
            static (state, source, checkpoint) => state.ApplyCheckpointEvent(source, checkpoint), token).ConfigureAwait(false);

    public ValueTask SaveStateAsync(ICommandActorContext context, BacktestingRunCommandState state, ICommand command) =>
        SaveStateAsync(context, state, command, CancellationToken.None);
    public async ValueTask SaveStateAsync(ICommandActorContext context, BacktestingRunCommandState state, ICommand command, CancellationToken token)
    {
        var events = await BacktestingRunAtomicPersistence.Save(state, command, EventSourceDb, writer, transactions, token).ConfigureAwait(false);
        await projector.DomainEventsProjectionAsync(events).ConfigureAwait(false);
    }

    protected override ValueTask DenormalizeEventsAsync(ICommandActorContext context, DomainEventCollection events) =>
        projector.DomainEventsProjectionAsync(events);
}
