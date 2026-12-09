using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Actor;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Model;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.State;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Commands;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Events.Domain;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command;

public static class RecordSystemAdminBacktestingRunPreparation
{
    extension(RecordSystemAdminBacktestingRunPreparationCommand command)
    {
        public ServiceResult<GuidResult> Execute(ICommandActorContext<SystemAdminBacktestingRunCommandActor> context, BacktestingRunCommandState state)
        {
            var owner = context as SystemAdminBacktestingRunCommandContext ?? throw new ArgumentException("Typed control context required.", nameof(context));
            var change = BacktestingRunComputation.Compute(command, state.Run, owner.ControlClock.GetUtcNow());
            if (!change.Accepted) return command.UpdateFailed(change.Rejection!);
            if (change.AlreadyApplied) return new ServiceOk<GuidResult>(new(command.CommandId));
            var source = new SystemAdminBacktestingRunPreparationRecordedEvent
            {
                CommandId = command.CommandId, EntityId = command.EntityId, AggregateId = command.EntityId.Format(),
                EventSource = command.EventSource, Run = change.Run,
                Subject = new(ActorType.Event, SystemAdminBacktestingRunPreparationRecordedEvent.Actor, SystemAdminBacktestingRunPreparationRecordedEvent.Verb, command.EntityId.Format())
            };
            return state.Update(source, command)
                ? new ServiceOk<GuidResult>(new(command.CommandId))
                : command.UpdateFailed("BACKTEST.RUN.EVENT_APPLY_FAILED");
        }
    }
}
