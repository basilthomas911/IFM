using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command;

public static class PrepareEsDailyExecutionGrant
{
    extension(PrepareEsDailyExecutionGrantCommand command)
    {
        public ServiceResult<GuidResult> Execute(EsDailyTradeExecutionCommandState state, DateTime now, TimeSpan maximumEvidenceAge)
        {
            var change = EsDailyExecutionModel.ComputePrepareGrant(state, command, now);
            if (!change.Accepted) return new ServiceFailed<GuidResult>(34900, change.Reason);
            if (!state.Update(EsDailyExecutionEventFactory.Create(state, command, command.OwnerGeneration, change, now), command))
                throw new InvalidOperationException("Validated grant preparation was not applied.");
            return new ServiceOk<GuidResult>(new(command.CommandId));
        }
    }
}
