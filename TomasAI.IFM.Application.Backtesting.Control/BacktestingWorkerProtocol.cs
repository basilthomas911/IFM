using TomasAI.IFM.Application.Backtesting.ResultViews;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Controller-created immutable process boundary. All paths are backend
/// owned; no secret values or generic actor commands cross the launch arguments.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BacktestingWorkerInvocation(int Version, BacktestingRun Run, BacktestingStartInput Input,
    string FrozenOperationPath, string SourceManifestPath, string StrategyPresetPath, string TargetManifestPath,
    string GenerationMetadataPath, string MutableDirectory, string ReadinessReceiptPath, string CompletionReceiptPath,
    Guid StackOwnerToken, StackProcessIdentity Controller, string StackOwnerReceiptPath);

/// <summary>One JSON line on redirected standard input. Replay is admitted only
/// after the control actor commits Replaying; EOF is a Stop, never permission to resume.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BacktestingWorkerCommand(int Version, Guid RunId, long Generation, Guid OperationId, string Kind);

/// <summary>Written atomically only after the actual startup command is Running,
/// feed/seed readiness and explicit capital setup qualify. Business source input
/// remains closed until the separate committed Replay command is received.</summary>
public sealed record BacktestingWorkerReadiness(int Version, Guid RunId, long Generation, string RequestSha256,
    string TargetRegistrySha256, StackProcessIdentity Worker, string ApplicationState, bool FeedsAndSeedsReady,
    bool CapitalReady, bool ReplayAdmissionClosed, string EvidencePath, string EvidenceSha256,
    string? RunApiBaseUrl = null, string? RunApiCapabilityFile = null);

/// <summary>Completion describes actual drained work and financial evidence.
/// An exit code, EOF, timeout or empty mailbox cannot manufacture these facts.</summary>
public sealed record BacktestingWorkerCompletion(int Version, Guid RunId, long Generation, Guid OperationId,
    string RequestSha256, string TargetRegistrySha256, string Outcome, bool AdmissionStopped, bool CausalWorkDrained,
    bool FinancialReconciled, string EvidencePath, string EvidenceSha256, string Detail, BacktestingWorkerChartArchive? ChartArchive = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BacktestingResultsArtifact? ResultsArchive = null);

public sealed record BacktestingWorkerChartArchive(string Path, long Bytes, string Sha256, long PointCount, long Revision);

public sealed record BacktestingWorkerOwnership(int Version, Guid RunId, long Generation, string TargetRegistrySha256,
    Guid StackOwnerToken, StackProcessIdentity Controller, StackProcessIdentity Worker, string InvocationSha256);

/// <summary>Worker-produced redacted failure, never raw process stderr. A
/// matching failed child must still exit before the control actor records Failed.</summary>
public sealed record BacktestingWorkerFailure(int Version, Guid RunId, long Generation, string RequestSha256,
    string TargetRegistrySha256, string Code, string Detail);
