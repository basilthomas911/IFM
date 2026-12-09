using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.State;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Actor;

/// <summary>Control-plane dependencies only; the control clock must remain physical while replay is frozen.</summary>
public sealed class SystemAdminBacktestingRunCommandContext(
    IActorSupervisor supervisor,
    IEventSourceActorStateRepository<BacktestingRunCommandState> repository,
    IEventProjector<SystemAdminBacktestingRunCommandActor> projector,
    ILogger<SystemAdminBacktestingRunCommandActor> logger,
    TimeProvider controlClock)
    : CommandActorContext(supervisor, new(ActorType.Command, SystemAdminBacktestingRunCommandActor.Actor)),
      ICommandActorContext<SystemAdminBacktestingRunCommandActor>
{
    public IEventSourceActorStateRepository<BacktestingRunCommandState> Repository { get; } = repository;
    public IEventProjector<SystemAdminBacktestingRunCommandActor> EventProjector { get; } = projector;
    public ILogger<SystemAdminBacktestingRunCommandActor> Logger { get; } = logger;
    public TimeProvider ControlClock { get; } = controlClock ?? throw new ArgumentNullException(nameof(controlClock));
}
