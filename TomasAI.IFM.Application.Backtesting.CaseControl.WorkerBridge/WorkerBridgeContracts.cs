using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

namespace TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;

/// <summary>Backend-owned, immutable package selection; submitted case data cannot supply executable arguments.</summary>
public sealed record WorkerV2LaunchPlan(int Version,WorkerV2Invocation Invocation,string InvocationPath,
    WorkerPinnedFile Executable,WorkerPinnedFile Assembly,WorkerPinnedFile PackageManifest);

public sealed record WorkerV2ProcessOptions(TimeSpan ReplyTimeout,TimeSpan ExitTimeout,
    bool AllowProtocolQualificationOnly=false)
{
    public static WorkerV2ProcessOptions Default=>new(TimeSpan.FromMinutes(5),TimeSpan.FromSeconds(30));
}

public interface IWorkerV2LaunchFactory
{
    /// <summary>Called once after durable Prepare acceptance; creates only this new attempt's owned inputs/resources.</summary>
    Task<WorkerV2LaunchPlan> PrepareAsync(ControlAttemptAddress attempt,JsonObject submittedInputs,CancellationToken token);
    /// <summary>Reads the previously retained exact plan. Never initializes resources, discovers latest binaries or launches.</summary>
    Task<WorkerV2LaunchPlan> ResolveAsync(ControlAttemptAddress attempt,CancellationToken token);
    /// <summary>Idempotent EffectOperationId-bound reset of exact owned mutable targets; preserves originals.</summary>
    Task ResetOwnedAsync(ControlAttemptAddress attempt,CancellationToken token);
}

public sealed record WorkerBridgeObservation(Guid RunId,long Generation,int ProcessId,long ProcessStartedUtcTicks,
    string WorkerAssemblySha256,string OwnershipSha256,bool ProtocolQualificationOnly);

public sealed record WorkerExitedRecoveryWitness(int Version,Guid RunId,long Generation,Guid ControllerId,long ControllerEpoch,
    WorkerProcessIdentity Worker,string OwnershipSha256,string ExitSha256,string SealSha256,DateTimeOffset ObservedAtUtc);
