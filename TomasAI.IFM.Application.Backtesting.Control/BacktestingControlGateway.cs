using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Commands;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Queries;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Time;

namespace TomasAI.IFM.Application.Backtesting.Control;

public interface IBacktestingControlReadiness { bool IsReady { get; } bool TradingBusinessActivated { get; } }
/// <summary>Concrete lifecycle/source qualification is required before accepting
/// a run. Bootstrap readiness alone is not worker or trading qualification.</summary>
public interface IBacktestingRunAdmissionReadiness
{
    bool IsQualified { get; }
    string? UnavailableReason { get; }
}
/// <summary>Backend-produced immutable request/target evidence. It is not an HTTP
/// input DTO and carries no reset credentials or caller-selected connection.</summary>
public sealed record BacktestingControlPredecessor(Guid? RunId, string TargetRegistrySha256);
public sealed record PreparedBacktestingControlStart(BacktestingRunId RunId, long Generation, Guid OperationId,
    string RequestSha256, string TargetRegistrySha256, string EvidenceSha256, string InfrastructureInstance, string Detail,
    BacktestingControlPredecessor? Predecessor = null);

public sealed class BacktestingControlFailure(int status, string reason) : InvalidOperationException(reason)
{
    public int Status { get; } = status;
}
/// <summary>Stable administrative command/query boundary. Only committed actor
/// receipts authorize lifecycle work; this class never resets or launches a worker.</summary>
public sealed class BacktestingControlGateway
{
    readonly IActorService actors;
    readonly IBacktestingControlReadiness readiness;
    readonly IBacktestingRunAdmissionReadiness admission;
    readonly TimeProvider clock;
    readonly BacktestingRunId statusQueryId = new(Guid.NewGuid());
    public BacktestingControlGateway(IActorService actors, IBacktestingControlReadiness readiness,
        IBacktestingRunAdmissionReadiness admission, TimeProvider? controlClock = null)
    {
        this.actors = actors ?? throw new ArgumentNullException(nameof(actors));
        this.readiness = readiness ?? throw new ArgumentNullException(nameof(readiness));
        this.admission = admission ?? throw new ArgumentNullException(nameof(admission));
        clock = controlClock ?? TimeProvider.System;
        if (clock is IMessageClockIdentity) throw new ArgumentException("The surviving control plane requires a physical clock.", nameof(controlClock));
    }
    void RequireReady()
    {
        if (!readiness.IsReady) throw new BacktestingControlFailure(503, "BACKTEST.CONTROL.BOOTSTRAP_PENDING");
        if (readiness.TradingBusinessActivated) throw new BacktestingControlFailure(503, "BACKTEST.CONTROL.TRADING_ACTIVATION_FORBIDDEN");
    }

    public async Task<BacktestingRun?> FindOperationAsync(Guid operationId, CancellationToken physicalCancellation)
    {
        RequireReady();
        if (operationId == Guid.Empty) throw new BacktestingControlFailure(400, "BACKTEST.OPERATION.IDENTITY_INVALID");
        var result = await actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingOperationQuery>(new()
        {
            EntityId = statusQueryId, OperationId = operationId,
            Subject = new(ActorType.Query, GetSystemAdminBacktestingOperationQuery.Actor, GetSystemAdminBacktestingOperationQuery.Verb, statusQueryId.Format())
        }, physicalCancellation).AsTask().WaitAsync(physicalCancellation).ConfigureAwait(false);
        if (!result.Success && result.ErrorCode == 404) return null;
        var receipt = Require(result);
        if (receipt.OperationId != operationId) throw new BacktestingControlFailure(503, "BACKTEST.CONTROL.OPERATION_RECEIPT_CONFLICT");
        return receipt;
    }

    public async Task<BacktestingControlStatus> GetStatusAsync(CancellationToken physicalCancellation)
    {
        RequireReady();
        var query = new GetSystemAdminBacktestingStatusQuery { EntityId = statusQueryId,
            Subject = new(ActorType.Query, GetSystemAdminBacktestingStatusQuery.Actor, GetSystemAdminBacktestingStatusQuery.Verb, statusQueryId.Format()) };
        return Require(await actors.RequestAsync<BacktestingControlStatus, GetSystemAdminBacktestingStatusQuery>(query, physicalCancellation)
            .AsTask().WaitAsync(physicalCancellation).ConfigureAwait(false));
    }
    public async Task<BacktestingRun> GetRunAsync(BacktestingRunId id, CancellationToken physicalCancellation)
    {
        RequireReady(); if (!id.IsValid) throw new BacktestingControlFailure(400, "BACKTEST.RUN.IDENTITY_INVALID");
        var receipt = Require(await actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingRunQuery>(new() { EntityId = id,
            Subject = new(ActorType.Query, GetSystemAdminBacktestingRunQuery.Actor, GetSystemAdminBacktestingRunQuery.Verb, id.Format()) }, physicalCancellation)
            .AsTask().WaitAsync(physicalCancellation).ConfigureAwait(false));
        if (receipt.Id != id) throw new BacktestingControlFailure(503, "BACKTEST.CONTROL.RECEIPT_IDENTITY_CONFLICT");
        return receipt;
    }
    public async Task<BacktestingRun> AcceptPreparedStartAsync(PreparedBacktestingControlStart prepared, CancellationToken physicalCancellation)
    {
        RequireReady(); ArgumentNullException.ThrowIfNull(prepared);
        if (!prepared.RunId.IsValid || prepared.Generation <= 0 || prepared.OperationId == Guid.Empty
            || !Hash(prepared.RequestSha256) || !Hash(prepared.TargetRegistrySha256) || !Hash(prepared.EvidenceSha256)
            || prepared.InfrastructureInstance is not { Length: 32 } || !prepared.InfrastructureInstance.All(char.IsAsciiHexDigitLower)
            || prepared.Predecessor is { } predecessor && (predecessor.RunId is { } previous
                ? previous == Guid.Empty || previous == prepared.RunId.Value || !Hash(predecessor.TargetRegistrySha256)
                : predecessor.TargetRegistrySha256 != "")
            || prepared.Detail is null || prepared.Detail.Length > 4096)
            throw new BacktestingControlFailure(400, "BACKTEST.START.PREPARED_IDENTITY_INVALID");
        var prior = await actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingOperationQuery>(new()
        {
            EntityId = prepared.RunId, OperationId = prepared.OperationId,
            Subject = new(ActorType.Query, GetSystemAdminBacktestingOperationQuery.Actor, GetSystemAdminBacktestingOperationQuery.Verb, prepared.RunId.Format())
        }, physicalCancellation).AsTask().WaitAsync(physicalCancellation).ConfigureAwait(false);
        if (prior.Success)
        {
            var original = Require(prior);
            if (original.Id != prepared.RunId || original.Generation != prepared.Generation || original.RequestSha256 != prepared.RequestSha256
                || original.TargetRegistrySha256 != prepared.TargetRegistrySha256 || original.InfrastructureInstance != prepared.InfrastructureInstance
                || original.PredecessorFenceRequired != (prepared.Predecessor is not null)
                || original.PreviousRunId != prepared.Predecessor?.RunId
                || (original.PreviousTargetSha256 ?? "") != (prepared.Predecessor?.TargetRegistrySha256 ?? ""))
                throw new BacktestingControlFailure(409, "BACKTEST.START.OPERATION_CONFLICT");
            return original; // A retry does not require a currently available worker.
        }
        if (prior.ErrorCode != 404) _ = Require(prior);
        if (prepared.Predecessor is { } expected)
        {
            var status = await GetStatusAsync(physicalCancellation).ConfigureAwait(false);
            if (status.ActiveRun is not null || status.CurrentRun is { IsTerminal: false }
                || status.CurrentRun?.Id.Value != expected.RunId
                || (status.CurrentRun?.TargetRegistrySha256 ?? "") != expected.TargetRegistrySha256)
                throw new BacktestingControlFailure(409, "BACKTEST.START.PREDECESSOR_CHANGED");
        }
        if (!admission.IsQualified) throw new BacktestingControlFailure(503, admission.UnavailableReason ?? "BACKTEST.WORKER.NOT_QUALIFIED");
        var command = new StartSystemAdminBacktestingRunCommand { CommandId = prepared.OperationId, EntityId = prepared.RunId,
            OperationId = prepared.OperationId, Generation = prepared.Generation, ExpectedRevision = 0,
            RequestSha256 = prepared.RequestSha256, TargetRegistrySha256 = prepared.TargetRegistrySha256,
            EvidenceSha256 = prepared.EvidenceSha256, InfrastructureInstance = prepared.InfrastructureInstance,
            PredecessorFenceRequired = prepared.Predecessor is not null, PreviousRunId = prepared.Predecessor?.RunId,
            PreviousTargetSha256 = prepared.Predecessor?.TargetRegistrySha256 ?? "",
            Detail = prepared.Detail, RequestedAtUtc = clock.GetUtcNow(),
            Subject = new(ActorType.Command, StartSystemAdminBacktestingRunCommand.Actor, StartSystemAdminBacktestingRunCommand.Verb, prepared.RunId.Format()) };
        var result = await actors.SendAsync<StartSystemAdminBacktestingRunCommand, BacktestingRunId>(command, prepared.RunId, physicalCancellation)
            .AsTask().WaitAsync(physicalCancellation).ConfigureAwait(false);
        if (!result.Success) throw Failure(result);
        // Source/projection/current-pointer are one transaction. Acceptance is
        // never inferred from a process launch, queue write or transient message.
        var accepted = await GetRunAsync(prepared.RunId, physicalCancellation).ConfigureAwait(false);
        if (accepted.OperationId != prepared.OperationId || accepted.Generation != prepared.Generation
            || accepted.RequestSha256 != prepared.RequestSha256 || accepted.TargetRegistrySha256 != prepared.TargetRegistrySha256
            || accepted.InfrastructureInstance != prepared.InfrastructureInstance || accepted.PredecessorFenceRequired != (prepared.Predecessor is not null)
            || accepted.PreviousRunId != prepared.Predecessor?.RunId
            || (accepted.PreviousTargetSha256 ?? "") != (prepared.Predecessor?.TargetRegistrySha256 ?? ""))
            throw new BacktestingControlFailure(503, "BACKTEST.CONTROL.ACCEPTED_RECEIPT_CONFLICT");
        return accepted;
    }
    public async Task<BacktestingRun> StopAsync(BacktestingRunId id, long generation, long expectedRevision,
        Guid operationId, string evidenceSha256, CancellationToken physicalCancellation)
    {
        if (generation <= 0 || expectedRevision <= 0 || operationId == Guid.Empty || !Hash(evidenceSha256))
            throw new BacktestingControlFailure(400, "BACKTEST.STOP.IDENTITY_INVALID");
        var current = await GetRunAsync(id, physicalCancellation).ConfigureAwait(false);
        if (current.Generation != generation) throw new BacktestingControlFailure(409, "BACKTEST.STOP.GENERATION_CONFLICT");
        if (current.IsTerminal || current.Stage == BacktestingRunStage.Stopping) return current;
        if (current.Revision != expectedRevision) throw new BacktestingControlFailure(409, "BACKTEST.STOP.REVISION_CONFLICT");
        var command = new StopSystemAdminBacktestingRunCommand { CommandId = operationId, EntityId = id, Generation = generation,
            ExpectedRevision = expectedRevision, EvidenceSha256 = evidenceSha256, RequestedAtUtc = clock.GetUtcNow(),
            Detail = "Stop requested through the surviving Backtesting control endpoint.",
            Subject = new(ActorType.Command, StopSystemAdminBacktestingRunCommand.Actor, StopSystemAdminBacktestingRunCommand.Verb, id.Format()) };
        var result = await actors.SendAsync<StopSystemAdminBacktestingRunCommand, BacktestingRunId>(command, id, physicalCancellation)
            .AsTask().WaitAsync(physicalCancellation).ConfigureAwait(false);
        if (!result.Success) throw Failure(result);
        var stopping = await GetRunAsync(id, physicalCancellation).ConfigureAwait(false);
        if (stopping.Generation != generation || stopping.Revision <= expectedRevision
            || !stopping.IsTerminal && stopping.Stage != BacktestingRunStage.Stopping)
            throw new BacktestingControlFailure(503, "BACKTEST.CONTROL.STOP_RECEIPT_NOT_COMMITTED");
        return stopping;
    }
    static T Require<T>(ServiceResult<T> result) where T : class
    { if (!result.Success) throw Failure(result); return result.Value ?? throw new BacktestingControlFailure(503, "BACKTEST.CONTROL.RECEIPT_MISSING"); }
    static BacktestingControlFailure Failure(ServiceResult result)
        => new(result.ErrorCode is 400 or 404 or 409 or 503 ? result.ErrorCode : 409, result.ErrorMessage);
    static bool Hash(string value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigitLower);
}
