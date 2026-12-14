using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command;

/// <summary>Pure command decision followed by one event-modeled state transition.</summary>
public static class AdoptEsDailyExposureEvidence
{
    extension(AdoptEsDailyExposureEvidenceCommand command)
    {
        public ServiceResult<GuidResult> Execute(EsDailyTradeExecutionCommandState state, DateTime now, TimeSpan maximumEvidenceAge)
        {
            ArgumentNullException.ThrowIfNull(command);
            ArgumentNullException.ThrowIfNull(state);
            if (command.OwnerGeneration != state.OwnerGeneration)
                return new ServiceFailed<GuidResult>(34900, "OwnerGenerationMismatch");
            var change = EsDailyExecutionModel.ComputeExposure(state, command, now);
            if (!change.Accepted) return new ServiceFailed<GuidResult>(34900, change.Reason);
            var source = EsDailyExecutionEventFactory.Create(state, command, command.OwnerGeneration, change, now);
            if (!state.Update(source, command))
                throw new InvalidOperationException("Preflighted execution transition was rejected during Apply.");
            return new ServiceOk<GuidResult>(new(command.CommandId));
        }
    }
}
