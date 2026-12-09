using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Events.Domain;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Model;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.State;

public sealed class BacktestingRunCommandState : BaseEventSourceActorState<BacktestingRunCommandState>
{
    public override ActorThreadId Id { get; set; } = default!;
    public BacktestingRun? Run { get; private set; }
    protected override bool Apply(IEvent source) => ApplyCheckpointEvent(source, false);
    internal bool ApplyCheckpointEvent(IEvent domainEvent, bool checkpoint) => domainEvent switch
    {
        SystemAdminBacktestingRunAcceptedEvent source => Apply(source.EntityId, source.CommandId, source.Run, BacktestingRunStage.Accepted, checkpoint),
        SystemAdminBacktestingRunQuiescenceRecordedEvent source => Apply(source.EntityId, source.CommandId, source.Run, BacktestingRunStage.Quiesced, checkpoint),
        SystemAdminBacktestingRunResetRecordedEvent source => Apply(source.EntityId, source.CommandId, source.Run, BacktestingRunStage.Reset, checkpoint),
        SystemAdminBacktestingRunPreparationRecordedEvent source => Apply(source.EntityId, source.CommandId, source.Run, BacktestingRunStage.Prepared, checkpoint),
        SystemAdminBacktestingRunReplayStartedEvent source => Apply(source.EntityId, source.CommandId, source.Run, BacktestingRunStage.Replaying, checkpoint),
        SystemAdminBacktestingRunStopRequestedEvent source => Apply(source.EntityId, source.CommandId, source.Run, BacktestingRunStage.Stopping, checkpoint),
        SystemAdminBacktestingRunStoppedEvent source => Apply(source.EntityId, source.CommandId, source.Run, BacktestingRunStage.Stopped, checkpoint),
        SystemAdminBacktestingRunCompletedEvent source => Apply(source.EntityId, source.CommandId, source.Run, BacktestingRunStage.Completed, checkpoint),
        SystemAdminBacktestingRunFailedEvent source => Apply(source.EntityId, source.CommandId, source.Run, BacktestingRunStage.Failed, checkpoint),
        _ => false
    };

    bool Apply(BacktestingRunId id, Guid commandId, BacktestingRun? next, BacktestingRunStage expectedStage, bool checkpoint)
    {
        if (!id.IsValid || next is null || next.Id != id || next.Stage != expectedStage || next.Generation <= 0 ||
            next.OperationId == Guid.Empty || !BacktestingRunComputation.Sha256(next.RequestSha256) ||
            !BacktestingRunComputation.Sha256(next.TargetRegistrySha256) || !BacktestingRunComputation.Sha256(next.EvidenceSha256) ||
            !ValidPredecessor(next) ||
            next.InfrastructureInstance is not { Length: 32 } || !next.InfrastructureInstance.All(char.IsAsciiHexDigitLower) ||
            next.AcceptedAtUtc == default || next.AcceptedAtUtc.Offset != TimeSpan.Zero ||
            next.UpdatedAtUtc.Offset != TimeSpan.Zero || next.UpdatedAtUtc < next.AcceptedAtUtc ||
            next.Detail is null || next.Detail.Length > 4096 ||
            commandId == Guid.Empty || next.LastCommandId != commandId ||
            // The repository deliberately replays creation(v1) before a complete
            // later checkpoint. Only that proven creation anchor may bridge a
            // source-store-validated gap; ordinary tails still require every step.
            checkpoint && Run is { } anchor && (anchor.Stage != BacktestingRunStage.Accepted || anchor.Revision != 1 || next.Revision <= 2)
            || !checkpoint && !AllowedTransition(Run?.Stage, expectedStage) ||
            expectedStage == BacktestingRunStage.Accepted && next.Revision != 1 ||
            next.Revision <= (Run?.Revision ?? 0) || !checkpoint && next.Revision != (Run?.Revision ?? 0) + 1 ||
            Run is { } current && (current.Id != id || current.Generation != next.Generation ||
                current.AcceptedAtUtc != next.AcceptedAtUtc || next.UpdatedAtUtc < current.UpdatedAtUtc ||
                current.OperationId != next.OperationId || current.RequestSha256 != next.RequestSha256 ||
                current.InfrastructureInstance != next.InfrastructureInstance || current.TargetRegistrySha256 != next.TargetRegistrySha256
                || current.PredecessorFenceRequired != next.PredecessorFenceRequired || current.PreviousRunId != next.PreviousRunId
                || (current.PreviousTargetSha256 ?? "") != (next.PreviousTargetSha256 ?? "")))
            return false;
        Run = next;
        return true;
    }

    static bool ValidPredecessor(BacktestingRun value) => value.PredecessorFenceRequired
        ? value.PreviousRunId is { } id ? id != Guid.Empty && id != value.Id.Value && BacktestingRunComputation.Sha256(value.PreviousTargetSha256)
            : string.IsNullOrEmpty(value.PreviousTargetSha256)
        : value.PreviousRunId is null && string.IsNullOrEmpty(value.PreviousTargetSha256);

    static bool AllowedTransition(BacktestingRunStage? previous, BacktestingRunStage next) => (previous, next) switch
    {
        (null, BacktestingRunStage.Accepted) => true,
        (BacktestingRunStage.Accepted, BacktestingRunStage.Quiesced) => true,
        (BacktestingRunStage.Quiesced, BacktestingRunStage.Reset) => true,
        (BacktestingRunStage.Reset, BacktestingRunStage.Prepared) => true,
        (BacktestingRunStage.Prepared, BacktestingRunStage.Replaying) => true,
        (BacktestingRunStage.Replaying, BacktestingRunStage.Completed) => true,
        (BacktestingRunStage.Stopping, BacktestingRunStage.Stopped) => true,
        (not null and not (BacktestingRunStage.Completed or BacktestingRunStage.Stopped or BacktestingRunStage.Failed), BacktestingRunStage.Failed) => true,
        (not null and not (BacktestingRunStage.Completed or BacktestingRunStage.Stopped or BacktestingRunStage.Failed or BacktestingRunStage.Stopping), BacktestingRunStage.Stopping) => true,
        _ => false
    };
}
