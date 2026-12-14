using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Validation;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Validation;

public static class EsDailyExecutionCommandValidation
{
    public static List<ValidationError> Validate(IEsDailyExecutionCommand command, string? expectedVerb = null)
    {
        var errors = new List<ValidationError>();
        if (command.CommandId == Guid.Empty) errors.Add(new("CommandId is empty."));
        if (command.EntityId.Format() is "none" or "" || command.EntityId.Format().Length > 256)
            errors.Add(new("EntityId is empty or exceeds its bound."));
        if (command.OwnerGeneration == Guid.Empty) errors.Add(new("OwnerGeneration is empty."));
        if (command.RouteTo != BoundedContextName.PortfolioBoundedContext ||
            expectedVerb is not null && command.Subject.Verb != expectedVerb)
            errors.Add(new("Command verb or bounded-context route is invalid."));
        if (command.Subject.ActorType != ActorType.Command || command.Subject.Name != ArmEsDailyExecutionCommand.Actor ||
            command.Subject.EntityId != command.EntityId.Format()) errors.Add(new("Command route does not match its owner."));
        return errors;
    }
}
