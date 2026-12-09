using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Commands;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Model;

/// <summary>Pure lifecycle decisions. Never resets a store, launches a process or resumes a trading run.</summary>
public static class BacktestingRunComputation
{
    public static BacktestingRunChange Compute(IBacktestingRunCommand command, BacktestingRun? current, DateTimeOffset controlNow)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!command.EntityId.IsValid || command.CommandId == Guid.Empty || command.Generation <= 0 ||
            command.ExpectedRevision < 0 || !Sha256(command.EvidenceSha256) || command.Detail is null || command.Detail.Length > 4096 ||
            controlNow == default || controlNow.Offset != TimeSpan.Zero || command.RequestedAtUtc == default ||
            command.RequestedAtUtc.Offset != TimeSpan.Zero || command.RequestedAtUtc > controlNow)
            return Reject("BACKTEST.RUN.INVALID_COMMAND");

        if (command is StartSystemAdminBacktestingRunCommand start)
        {
            if (start.OperationId == Guid.Empty || !Sha256(start.RequestSha256) || !Sha256(start.TargetRegistrySha256) ||
                start.InfrastructureInstance is null || start.InfrastructureInstance.Length != 32 ||
                start.InfrastructureInstance.Any(character => !char.IsAsciiHexDigitLower(character)) ||
                start.ExpectedRevision != 0 || start.RequestedAtUtc == default || start.RequestedAtUtc.Offset != TimeSpan.Zero ||
                start.RequestedAtUtc > controlNow)
                return Reject("BACKTEST.RUN.INVALID_START");
            if (start.PredecessorFenceRequired && (start.PreviousRunId is { } previous
                    ? previous == Guid.Empty || previous == start.EntityId.Value || !Sha256(start.PreviousTargetSha256)
                    : !string.IsNullOrEmpty(start.PreviousTargetSha256))
                || !start.PredecessorFenceRequired && (start.PreviousRunId is not null || !string.IsNullOrEmpty(start.PreviousTargetSha256)))
                return Reject("BACKTEST.RUN.INVALID_PREDECESSOR_FENCE");
            if (current is not null)
                return current.Id == start.EntityId && current.OperationId == start.OperationId &&
                    current.Generation == start.Generation && current.RequestSha256 == start.RequestSha256 &&
                    current.InfrastructureInstance == start.InfrastructureInstance && current.TargetRegistrySha256 == start.TargetRegistrySha256
                    && current.PredecessorFenceRequired == start.PredecessorFenceRequired && current.PreviousRunId == start.PreviousRunId
                    && (current.PreviousTargetSha256 ?? "") == (start.PreviousTargetSha256 ?? "")
                    ? new(current, AlreadyApplied: true)
                    : Reject("BACKTEST.RUN.START_IDENTITY_CONFLICT");
            return new(new BacktestingRun
            {
                Id = start.EntityId, Revision = 1, Generation = start.Generation, OperationId = start.OperationId,
                RequestSha256 = start.RequestSha256, InfrastructureInstance = start.InfrastructureInstance,
                TargetRegistrySha256 = start.TargetRegistrySha256, Stage = BacktestingRunStage.Accepted,
                EvidenceSha256 = start.EvidenceSha256, Detail = start.Detail, LastCommandId = start.CommandId,
                AcceptedAtUtc = controlNow, UpdatedAtUtc = controlNow, PredecessorFenceRequired = start.PredecessorFenceRequired,
                PreviousRunId = start.PreviousRunId, PreviousTargetSha256 = start.PreviousTargetSha256 ?? ""
            });
        }

        if (current is null || current.Id != command.EntityId) return Reject("BACKTEST.RUN.NOT_FOUND");
        if (current.Generation != command.Generation) return Reject("BACKTEST.RUN.GENERATION_FENCED");
        if (command.ExpectedRevision != current.Revision) return Reject("BACKTEST.RUN.REVISION_CONFLICT");
        if (controlNow < current.UpdatedAtUtc) return Reject("BACKTEST.RUN.CONTROL_CLOCK_REGRESSION");
        if (current.Stage is BacktestingRunStage.Completed or BacktestingRunStage.Stopped or BacktestingRunStage.Failed)
            return Reject("BACKTEST.RUN.TERMINAL");
        var stage = command switch
        {
            RecordSystemAdminBacktestingRunQuiescenceCommand when current.Stage == BacktestingRunStage.Accepted => BacktestingRunStage.Quiesced,
            RecordSystemAdminBacktestingRunResetCommand when current.Stage == BacktestingRunStage.Quiesced => BacktestingRunStage.Reset,
            RecordSystemAdminBacktestingRunPreparationCommand when current.Stage == BacktestingRunStage.Reset => BacktestingRunStage.Prepared,
            BeginSystemAdminBacktestingReplayCommand when current.Stage == BacktestingRunStage.Prepared => BacktestingRunStage.Replaying,
            StopSystemAdminBacktestingRunCommand when current.Stage != BacktestingRunStage.Stopping => BacktestingRunStage.Stopping,
            RecordSystemAdminBacktestingRunStoppedCommand when current.Stage == BacktestingRunStage.Stopping => BacktestingRunStage.Stopped,
            CompleteSystemAdminBacktestingRunCommand when current.Stage == BacktestingRunStage.Replaying => BacktestingRunStage.Completed,
            FailSystemAdminBacktestingRunCommand when !string.IsNullOrWhiteSpace(command.Detail) => BacktestingRunStage.Failed,
            _ => (BacktestingRunStage?)null
        };
        if (stage is null) return Reject("BACKTEST.RUN.STAGE_OUT_OF_ORDER");
        return new(current with
        {
            Revision = checked(current.Revision + 1), Stage = stage.Value, UpdatedAtUtc = controlNow,
            EvidenceSha256 = command.EvidenceSha256, Detail = command.Detail, LastCommandId = command.CommandId
        });
    }

    public static bool Sha256(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigitLower);
    static BacktestingRunChange Reject(string reason) => new(null, reason);
}
