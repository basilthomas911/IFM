using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command;

public static class AdoptEsDailySubmissionRecovery
{
    extension(AdoptEsDailySubmissionRecoveryCommand command)
    {
        public ServiceResult<GuidResult> Execute(EsDailyTradeExecutionCommandState state, DateTime now, TimeSpan maximumEvidenceAge)
        {
            var change = EsDailyExecutionModel.ComputeRecovery(state, command, now, maximumEvidenceAge);
            if (!change.Accepted) return new ServiceFailed<GuidResult>(34900, change.Reason);
            var source = EsDailyExecutionEventFactory.Create(state, command, command.OwnerGeneration, change, now);
            if (!state.Update(source, command)) throw new InvalidOperationException("Prepared recovery event was rejected during Apply.");
            return new ServiceOk<GuidResult>(new(command.CommandId));
        }
    }
}
