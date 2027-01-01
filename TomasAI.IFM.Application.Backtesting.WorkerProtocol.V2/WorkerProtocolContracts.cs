using System.Text.Json.Serialization;

namespace TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

public sealed record WorkerProcessIdentity(int ProcessId,long ProcessStartedUtcTicks,string ExecutablePath,string ExecutableSha256);
public sealed record WorkerPinnedFile(string Path,long Bytes,string Sha256);
public sealed record WorkerConfigurationFiles(WorkerPinnedFile Application,WorkerPinnedFile Development);
public enum WorkerV2ExecutionMode { NormalApplication,ProtocolQualificationOnly }
/// <summary>Actual normal v1 source/preset/target payload is retained, but its ownership/admission protocol is independently version two.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WorkerV2Invocation(int Version,Guid RunId,long Generation,Guid ControllerId,long ControllerEpoch,Guid WorkerToken,Guid StartOperationId,
    string SubmittedRequestSha256,string ResolvedCaseSha256,string ControlNamespace,string LegacyInventorySha256,string LegacyTrustSha256,
    WorkerProcessIdentity Controller,WorkerPinnedFile NormalInvocation,WorkerPinnedFile WorkerAssembly,WorkerPinnedFile SourceManifest,
    WorkerPinnedFile StrategyPreset,WorkerPinnedFile TargetManifest,WorkerPinnedFile GenerationMetadata,
    string MutableDirectory,string ProtocolDirectory,string CapabilityFile,string WorkerOwnershipPath,
    WorkerPinnedFile? PreparedHistoryPathBindings=null,WorkerV2ExecutionMode ExecutionMode=WorkerV2ExecutionMode.NormalApplication,string? RuntimeStateRoot=null,WorkerConfigurationFiles? ConfigurationFiles=null,WorkerPinnedFile? RuntimePackageManifest=null,WorkerPinnedFile? SupervisionProfile=null,WorkerPinnedFile? SupervisionIdentity=null,WorkerOrderingBinding? Ordering=null);
public enum WorkerV2CommandKind { Replay,Seal,AuthenticateAndFence,Inspect,Shutdown }
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WorkerV2Command(int Version,Guid RunId,long Generation,Guid ControllerId,long ControllerEpoch,Guid OperationId,
    WorkerV2CommandKind Kind,string SubmittedRequestSha256,string ResolvedCaseSha256,string CapabilitySha256,WorkerProcessIdentity? ControllerProcess=null);
public sealed record WorkerSourceWatermark(string SourceId,long Ordinal);
public sealed record WorkerV2FinalCut(DateTimeOffset BusinessUtc,long FrameSequence,string? LastSourceId,long LastSourceOrdinal,
    ulong NativeAcknowledgedSequence,string LastFrameKind,WorkerSourceWatermark[] Sources);
public sealed record WorkerV2Ownership(int Version,Guid RunId,long Generation,Guid WorkerToken,string SubmittedRequestSha256,string ResolvedCaseSha256,
    WorkerProcessIdentity Worker,string WorkerAssemblySha256,string InvocationSha256,string TargetManifestSha256,string GenerationMetadataSha256,
    Guid LaunchControllerId,long LaunchControllerEpoch);
public sealed record WorkerV2Seal(int Version,Guid RunId,long Generation,Guid ControllerId,long ControllerEpoch,Guid OperationId,
    string Reason,WorkerV2FinalCut? FinalCut,bool BusinessAdmissionEstablished,bool PermanentlyClosed,DateTimeOffset WrittenAtUtc);
public sealed record WorkerV2Reply(int Version,Guid RunId,long Generation,Guid OperationId,Guid ControllerId,long ControllerEpoch,string Status,string Code,
    WorkerV2Ownership Ownership,bool AdmissionClosed,WorkerV2FinalCut? FinalCut,bool BusinessAdmissionEstablished,
    string? ReadinessEvidenceSha256=null,string? FinancialEvidenceSha256=null,bool FinancialReconciled=false,bool OriginalsPreserved=false,
    string[]? PendingOriginalEvidenceFiles=null,bool NormalApplicationStarted=false,bool NormalApplicationJoined=false,string? Detail=null);
public sealed record WorkerV2FinancialAtCut(int Version,Guid RunId,long Generation,string SubmittedRequestSha256,string ResolvedCaseSha256,
    WorkerV2FinalCut? Cut,System.Text.Json.JsonElement Financial,System.Text.Json.JsonElement Checkpoint,bool FinancialReconciled,
    bool SubscriptionsQualified,bool RequiredProjectionsQualified,bool UnexpectedExposure,int PendingReplayOperationCount,bool OriginalsPreserved,
    bool ReadOnlyReconciliation=true)
{
    public bool Complete=>FinancialReconciled&&SubscriptionsQualified&&RequiredProjectionsQualified&&!UnexpectedExposure&&PendingReplayOperationCount==0&&OriginalsPreserved;
}
public enum WorkerEpochEffect { Startup,ReadSource,AdmitFrame,DispatchEstablished,AdvanceClock,PrepareHistory,PublishReadiness,ReconcileAtCut,Shutdown }
public interface IWorkerEpochProtocol
{
    Guid RunId{get;}long Generation{get;}bool AdmissionClosed{get;}bool BusinessAdmissionEstablished{get;}
    CancellationToken StopAdmission{get;}CancellationToken StartupCancellation{get;}
    ValueTask RequireAsync(WorkerEpochEffect effect,CancellationToken cancellation);
    void ObserveQuiescentBoundary(WorkerV2FinalCut cut);
    void BeginAdmittedFrame();
    WorkerV2FinalCut? LastCut{get;}
}
/// <summary>One attempt per worker process. All linked normal harness code uses the installed protocol, never an environment fallback.</summary>
public static class WorkerEpochProtocolScope
{
    static IWorkerEpochProtocol? current;
    public static IWorkerEpochProtocol? Current=>Volatile.Read(ref current);
    public static IDisposable Install(IWorkerEpochProtocol protocol)
    {if(Interlocked.CompareExchange(ref current,protocol,null) is not null)throw new InvalidOperationException("WORKER.V2.ALREADY_BOUND");return new Binding(protocol);}
    sealed class Binding(IWorkerEpochProtocol protocol):IDisposable
    {public void Dispose(){if(!ReferenceEquals(Interlocked.CompareExchange(ref current,null,protocol),protocol))throw new InvalidOperationException("WORKER.V2.BINDING_CHANGED");}}
}

public sealed record WorkerOrderingBinding(WorkerPinnedFile Profile,string SourcesSha256,string TimerProfileSha256);
