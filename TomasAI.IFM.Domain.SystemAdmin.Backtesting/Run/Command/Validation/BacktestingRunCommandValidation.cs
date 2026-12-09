using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Actor;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Commands;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.Validation;

namespace TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Validation;

internal static class BacktestingRunCommandValidation
{
    internal static List<ValidationError> Validate(IBacktestingRunCommand command, string verb)
    {
        var errors = new List<ValidationError>();
        if (command.CommandId == Guid.Empty || !command.EntityId.IsValid)
            errors.Add(new("BACKTEST.RUN.IDENTITY_INVALID", "Run and command identities are required."));
        if (command.Subject.ActorType != ActorType.Command ||
            command.Subject.Name != SystemAdminBacktestingRunCommandActor.Actor || command.Subject.Verb != verb ||
            command.Subject.EntityId != command.EntityId.Format())
            errors.Add(new("BACKTEST.RUN.SUBJECT_INVALID", "The subject must match the concrete actor, verb and run identity."));
        if (command.Generation <= 0 || command.ExpectedRevision < 0)
            errors.Add(new("BACKTEST.RUN.FENCE_INVALID", "A positive generation and nonnegative revision are required."));
        return errors;
    }
}
