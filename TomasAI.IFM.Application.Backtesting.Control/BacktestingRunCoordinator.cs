using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Commands;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Reconciles committed control state, never an HTTP request or an
/// uncommitted notification. The surviving host owns serialization and physical
/// supervision. Repeated steps use the same external operation identity. Actor
/// revisions fence Stop races and callbacks from replaced workers.</summary>
public sealed class BacktestingRunCoordinator(BacktestingControlGateway gateway, IActorService actors, IBacktestingRunEffects effects)
{
    readonly SemaphoreSlim serial = new(1, 1);

    public Task<BacktestingRun> AdvanceAsync(BacktestingRun notification, CancellationToken physicalCancellation) =>
        ReconcileAsync(notification, recovering: false, physicalCancellation);

    /// <summary>A new controller must call this before accepting another Start.
    /// Interrupted work is quiesced and explicitly failed; replay never resumes.</summary>
    public Task<BacktestingRun> RecoverAsync(BacktestingRun notification, CancellationToken physicalCancellation) =>
        ReconcileAsync(notification, recovering: true, physicalCancellation);

    /// <summary>Ordinary worker failure is distinct from an interrupted controller.
    /// Both must prove real writer quiescence before the actor records Failed.</summary>
    public Task<BacktestingRun> FailAsync(BacktestingRun notification, string reason, CancellationToken physicalCancellation)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 3500) throw new ArgumentException("A bounded safe failure reason is required.", nameof(reason));
        return ReconcileAsync(notification, recovering: true, physicalCancellation, reason);
    }

    async Task<BacktestingRun> ReconcileAsync(BacktestingRun notification, bool recovering, CancellationToken token, string? failureReason = null)
    {
        ArgumentNullException.ThrowIfNull(notification);
        await serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var status = await gateway.GetStatusAsync(token).ConfigureAwait(false);
            var run = status.CurrentRun ?? throw new InvalidOperationException("BACKTEST.CONTROL.CURRENT_RUN_MISSING");
            RequireSameAttempt(notification, run);
            // Old notifications carry no authority to repeat an effect.
            if (run.IsTerminal || notification.Revision != run.Revision) return run;
            var step = recovering ? failureReason is null ? "ControllerRecoveryQuiescence" : "WorkerFailureQuiescence" : run.Stage.ToString();
            var effect = BacktestingRunEffect.Create(run, step);
            BacktestingRunEffectReceipt? receipt;
            try
            {
                receipt = recovering || run.Stage is BacktestingRunStage.Accepted or BacktestingRunStage.Stopping
                    ? await effects.QuiesceAsync(effect, token).ConfigureAwait(false)
                    : run.Stage switch
                {
                    BacktestingRunStage.Quiesced => await effects.ResetAsync(effect, token).ConfigureAwait(false),
                    BacktestingRunStage.Reset => await effects.PrepareAsync(effect, token).ConfigureAwait(false),
                    BacktestingRunStage.Prepared => null, // Commit replay admission before starting its worker.
                    BacktestingRunStage.Replaying => await effects.ReplayAndDrainAsync(effect, token).ConfigureAwait(false),
                    _ => throw new InvalidOperationException("BACKTEST.CONTROL.UNSUPPORTED_STAGE")
                };
            }
            catch (BacktestingCompletionRejection rejected)
            {
                // This exception is emitted only AFTER concrete effects joined
                // all owned writers and retained their exact quiescence proof.
                // Invalid worker bytes never authorize Stopped/Completed/reset.
                rejected.Quiescence.Require(effect);
                receipt = rejected.Quiescence;
                failureReason = rejected.Message + " CompletionRejectionSha256=" + rejected.RejectionSha256;
                recovering = true;
            }
            receipt?.Require(effect);
            // Re-read the committed pointer after external work. Stop and a new
            // generation must win over a late preparation/replay callback.
            var after = (await gateway.GetStatusAsync(token).ConfigureAwait(false)).CurrentRun
                ?? throw new InvalidOperationException("BACKTEST.CONTROL.CURRENT_RUN_MISSING");
            RequireSameAttempt(run, after);
            if (after.Revision != run.Revision || after.IsTerminal) return after;
            return recovering
                ? await CommitAsync<FailSystemAdminBacktestingRunCommand>(run, effect, receipt!, FailSystemAdminBacktestingRunCommand.Verb, token, failureReason).ConfigureAwait(false)
                : run.Stage switch
                {
                    BacktestingRunStage.Accepted => await CommitAsync<RecordSystemAdminBacktestingRunQuiescenceCommand>(run, effect, receipt!, RecordSystemAdminBacktestingRunQuiescenceCommand.Verb, token).ConfigureAwait(false),
                    BacktestingRunStage.Quiesced => await CommitAsync<RecordSystemAdminBacktestingRunResetCommand>(run, effect, receipt!, RecordSystemAdminBacktestingRunResetCommand.Verb, token).ConfigureAwait(false),
                    BacktestingRunStage.Reset => await CommitAsync<RecordSystemAdminBacktestingRunPreparationCommand>(run, effect, receipt!, RecordSystemAdminBacktestingRunPreparationCommand.Verb, token).ConfigureAwait(false),
                    BacktestingRunStage.Prepared => await CommitAsync<BeginSystemAdminBacktestingReplayCommand>(run, effect,
                        new(run.Id.Value, run.Generation, effect.OperationId, run.TargetRegistrySha256, run.EvidenceSha256,
                            "Replay admission authorized by committed preparation; worker execution is a separate effect."), BeginSystemAdminBacktestingReplayCommand.Verb, token).ConfigureAwait(false),
                    BacktestingRunStage.Replaying => await CommitAsync<CompleteSystemAdminBacktestingRunCommand>(run, effect, receipt!, CompleteSystemAdminBacktestingRunCommand.Verb, token).ConfigureAwait(false),
                    BacktestingRunStage.Stopping => await CommitAsync<RecordSystemAdminBacktestingRunStoppedCommand>(run, effect, receipt!, RecordSystemAdminBacktestingRunStoppedCommand.Verb, token).ConfigureAwait(false),
                    _ => throw new InvalidOperationException("BACKTEST.CONTROL.UNSUPPORTED_STAGE")
                };
        }
        finally { serial.Release(); }
    }

    async Task<BacktestingRun> CommitAsync<T>(BacktestingRun run, BacktestingRunEffect effect, BacktestingRunEffectReceipt receipt,
        string verb, CancellationToken token, string? failureReason = null) where T : class, IBacktestingRunCommand
    {
        receipt.Require(effect);
        // Commands are immutable records. Populate their common contract through
        // explicit record construction, preserving the normal actor command path.
        var now = TimeProvider.System.GetUtcNow();
        var detail = failureReason is null ? receipt.Detail : "Run operation failed: " + failureReason + ". " + receipt.Detail;
        var command = CreateCommand<T>(run, effect.OperationId, receipt.EvidenceSha256, detail, now, verb, failureReason is null);
        var result = await actors.SendAsync<T, BacktestingRunId>(command, run.Id, token).AsTask().WaitAsync(token).ConfigureAwait(false);
        if (!result.Success) throw new BacktestingControlFailure(result.ErrorCode, result.ErrorMessage ?? "BACKTEST.CONTROL.STEP_COMMIT_FAILED");
        return await gateway.GetRunAsync(run.Id, token).ConfigureAwait(false);
    }

    static T CreateCommand<T>(BacktestingRun r, Guid id, string hash, string detail, DateTimeOffset now, string verb, bool controllerRecovery) where T : IBacktestingRunCommand
    {
        var subject = new ActorSubject(ActorType.Command, "SystemAdminBacktestingRunCommand", verb, r.Id.Format());
        IBacktestingRunCommand command = typeof(T).Name switch
        {
            nameof(RecordSystemAdminBacktestingRunQuiescenceCommand) => new RecordSystemAdminBacktestingRunQuiescenceCommand { CommandId = id, EntityId = r.Id, Generation = r.Generation, ExpectedRevision = r.Revision, EvidenceSha256 = hash, Detail = detail, RequestedAtUtc = now, Subject = subject },
            nameof(RecordSystemAdminBacktestingRunResetCommand) => new RecordSystemAdminBacktestingRunResetCommand { CommandId = id, EntityId = r.Id, Generation = r.Generation, ExpectedRevision = r.Revision, EvidenceSha256 = hash, Detail = detail, RequestedAtUtc = now, Subject = subject },
            nameof(RecordSystemAdminBacktestingRunPreparationCommand) => new RecordSystemAdminBacktestingRunPreparationCommand { CommandId = id, EntityId = r.Id, Generation = r.Generation, ExpectedRevision = r.Revision, EvidenceSha256 = hash, Detail = detail, RequestedAtUtc = now, Subject = subject },
            nameof(BeginSystemAdminBacktestingReplayCommand) => new BeginSystemAdminBacktestingReplayCommand { CommandId = id, EntityId = r.Id, Generation = r.Generation, ExpectedRevision = r.Revision, EvidenceSha256 = hash, Detail = detail, RequestedAtUtc = now, Subject = subject },
            nameof(CompleteSystemAdminBacktestingRunCommand) => new CompleteSystemAdminBacktestingRunCommand { CommandId = id, EntityId = r.Id, Generation = r.Generation, ExpectedRevision = r.Revision, EvidenceSha256 = hash, Detail = detail, RequestedAtUtc = now, Subject = subject },
            nameof(RecordSystemAdminBacktestingRunStoppedCommand) => new RecordSystemAdminBacktestingRunStoppedCommand { CommandId = id, EntityId = r.Id, Generation = r.Generation, ExpectedRevision = r.Revision, EvidenceSha256 = hash, Detail = detail, RequestedAtUtc = now, Subject = subject },
            nameof(FailSystemAdminBacktestingRunCommand) => new FailSystemAdminBacktestingRunCommand { CommandId = id, EntityId = r.Id, Generation = r.Generation, ExpectedRevision = r.Revision, EvidenceSha256 = hash, Detail = (controllerRecovery ? "Interrupted controller; replay was not resumed. " : "") + detail[..Math.Min(detail.Length, 3900)], RequestedAtUtc = now, Subject = subject },
            _ => throw new NotSupportedException("BACKTEST.CONTROL.STEP_COMMAND_UNSUPPORTED")
        };
        return (T)command;
    }
    static void RequireSameAttempt(BacktestingRun expected, BacktestingRun actual)
    {
        if (expected.Id != actual.Id || expected.Generation != actual.Generation || expected.OperationId != actual.OperationId
            || expected.RequestSha256 != actual.RequestSha256 || expected.TargetRegistrySha256 != actual.TargetRegistrySha256
            || expected.InfrastructureInstance != actual.InfrastructureInstance)
            throw new InvalidOperationException("BACKTEST.CONTROL.EFFECT_ATTEMPT_FENCED");
    }
}
