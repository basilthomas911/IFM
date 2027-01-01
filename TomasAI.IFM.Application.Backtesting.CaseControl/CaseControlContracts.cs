using System.Text.Json.Nodes;

namespace TomasAI.IFM.Application.Backtesting.CaseControl;

public enum ControlPermission { Read,Start,Stop,Reset,Recover,Report }
public enum ControlPhase { Accepted,Preparing,Ready,Launching,Running,Finalizing,Terminal }
public enum ControlOutcome { None,Passed,Failed,Stopped }
public enum ControlReconciliation { NotRequired,Pending,Complete,Incomplete }
public enum ControlWorkerState { NotCreated,Prepared,Running,Joined,Unjoined }
public enum ControlEvidenceState { Pending,Complete,Incomplete }
public enum ControlCloseReason { UserStop,EndOfFile,Failure,OverallTimeout,NoProgressTimeout,ControllerRecovery,PhaseTimeout }

public sealed record StartControlRequest(Guid OperationId,long ExpectedRevision,JsonObject SubmittedInputs);
public sealed record MutateControlRequest(Guid OperationId,Guid RunId,long Generation,long ExpectedRevision);
public sealed record QualifiedControlCase(string ResolvedCaseSha256,string QualificationSha256,DateTimeOffset AdmissionUtc,DateTimeOffset BusinessEndExclusiveUtc);
public sealed record ControlAttemptAddress(Guid RunId,long Generation,string SubmittedRequestSha256,string ResolvedCaseSha256,long OwnerEpoch,Guid? EffectOperationId=null);
public sealed record ControlBusinessCut(DateTimeOffset BusinessUtc,long SourceOrdinal,long FrameSequence,string NativeWatermark);
public sealed record ControlledWorkerIdentity(Guid WorkerToken,int ProcessId,DateTimeOffset ProcessStartedAtUtc,string ResourceOwnerSha256,string ProtocolVersion);
public sealed record ControlPendingObligation(string OperationId,string BrokerIdentity,DateTimeOffset? ResponseDueUtc,string Disposition,string OriginalEvidenceSha256);
public sealed record WorkerCloseReceipt(bool Authenticated,bool AdmissionClosed,ControlledWorkerIdentity? Worker,ControlBusinessCut? FinalCut,ControlPendingObligation[] PendingObligations,string EvidenceSha256,bool BusinessAdmissionEstablished=true);
public sealed record ControlEstablishedTerminal(string OperationId,DateTimeOffset BusinessUtc,string NormalProtocol,string EvidenceSha256);
public sealed record WorkerDrainReceipt(bool Joined,ControlBusinessCut? ObservedFinalCut,ControlReconciliation Reconciliation,bool OriginalsPreserved,bool UnexpectedExposure,ControlPendingObligation[] PendingObligations,string EvidenceSha256,ControlEstablishedTerminal[]? CompletedAtCut=null);
public sealed record WorkerRecoveryReceipt(bool AuthenticatedSameAttempt,bool EpochFenceEstablished,ControlledWorkerIdentity? Worker,string EvidenceSha256);

public sealed record ControlAttempt(Guid RunId,long Generation,Guid StartOperationId,string SubmittedRequestSha256,string ResolvedCaseSha256,string QualificationSha256,
    long Revision,long OwnerEpoch,ControlPhase Phase,ControlOutcome Outcome,ControlReconciliation Reconciliation,ControlWorkerState Worker,ControlEvidenceState Evidence,
    DateTimeOffset AcceptedAtUtc,DateTimeOffset AdmissionUtc,DateTimeOffset BusinessEndExclusiveUtc,JsonObject SubmittedInputs,
    ControlledWorkerIdentity? WorkerIdentity=null,ControlBusinessCut? FinalCut=null,ControlPendingObligation[]? PendingObligations=null,
    bool AdmissionClosed=true,bool UserStopRequested=false,string? MandatoryFailure=null,string? FailurePhase=null,long FinalizerEpoch=0,string? TerminalEvidenceSha256=null,string? AdmissionFenceEvidenceSha256=null,string? FailureCode=null);
public sealed record ControlTerminalRecord(Guid RunId,long Generation,ControlOutcome Outcome,ControlReconciliation Reconciliation,ControlWorkerState Worker,ControlEvidenceState Evidence,ControlBusinessCut? FinalCut,string EvidenceSha256,long Revision);
public sealed record ControlInvalidation(Guid RunId,long Generation,string EvidenceSha256,string Reason,DateTimeOffset ObservedAtUtc);
public sealed record ControlRecoveryResolution(Guid RunId,long Generation,long ControllerEpoch,string OriginalTerminalEvidenceSha256,bool Joined,bool AdmissionClosed,ControlReconciliation Reconciliation,ControlEvidenceState Evidence,ControlPendingObligation[] PendingObligations,string EvidenceSha256,DateTimeOffset ObservedAtUtc);
public sealed record ControlLateWorkerIdentity(Guid RunId,long Generation,long ControllerEpoch,string OriginalTerminalEvidenceSha256,ControlledWorkerIdentity Worker,string EvidenceSha256);
public sealed record ControlRecoveryOperation(Guid RunId,long Generation,long ControllerEpoch,Guid OperationId);
public sealed record ControlEffectWitness(Guid EffectId,Guid RunId,long Generation,long ControllerEpoch,string Kind,string Status,DateTimeOffset StartedAtUtc,DateTimeOffset? FinishedAtUtc=null,string? EvidenceSha256=null);
public sealed record ControlJournalWitness(string Kind,Guid? RunId,long? Generation,long OwnerEpoch,long AttemptRevision,DateTimeOffset AtUtc,string Detail);
public sealed record CaseControlState(int Version=2,long LastGeneration=0,ControlAttempt? Current=null,ControlTerminalRecord[]? Terminals=null,ControlInvalidation[]? Invalidations=null,ControlJournalWitness[]? Journal=null,ControlRecoveryResolution[]? RecoveryResolutions=null,ControlLateWorkerIdentity[]? LateWorkers=null,ControlRecoveryOperation? ActiveRecovery=null,ControlRecoveryOperation? ActiveReset=null,ControlEffectWitness[]? Effects=null);
public sealed record CaseControllerOptions(TimeSpan PhaseTimeout,TimeSpan CleanupTimeout,int MaximumJournalEntries=4096,int MaximumTerminalAttempts=1024)
{
    public static CaseControllerOptions Default=>new(TimeSpan.FromMinutes(5),TimeSpan.FromSeconds(30));
}
public interface ICaseControlAuthorization { ValueTask AuthorizeAsync(string capability,ControlPermission permission,CancellationToken token); }
public interface ICaseControlPreflight { Task<QualifiedControlCase> VerifyAsync(JsonObject submittedInputs,CancellationToken token); }
/// <summary>
/// The boundary must independently reject stale controller epochs before EVERY effect, including after asynchronous waits.
/// CloseAdmission permanently seals this run/generation against pending/future launch completion, discovers an in-flight child
/// by the durable attempt token even when its PID reply is missing, and returns the original last admitted cut.
/// Close/Drain are idempotent for run/generation; they never advance business time or invent financial cancellation/close evidence.
/// Drain joins all owned writers/children and preserves original evidence. Reset uses EffectOperationId as its exact retry identity,
/// is confined to owned mutable targets, and must preserve immutable originals. Recovery authenticates PID AND process-start AND
/// resource identity and never creates/relaunches trading. Caller timeouts do not imply these physical effects joined.
/// Version-one workers cannot implement this contract; an adapter must report SupportsEpochFenceAndFinalCut=false until qualified.
/// </summary>
public interface ICaseControlWorkerBoundary
{
    bool SupportsEpochFenceAndFinalCut {get;}
    Task PrepareAsync(ControlAttemptAddress attempt,JsonObject submittedInputs,CancellationToken token);
    Task<ControlledWorkerIdentity> StartAsync(ControlAttemptAddress attempt,CancellationToken token);
    Task<WorkerCloseReceipt> CloseAdmissionAsync(ControlAttemptAddress attempt,ControlledWorkerIdentity? worker,ControlCloseReason reason,CancellationToken token);
    Task<WorkerDrainReceipt> DrainAndJoinAsync(ControlAttemptAddress attempt,WorkerCloseReceipt closed,CancellationToken token);
    Task<WorkerRecoveryReceipt> AuthenticateAndFenceExistingAsync(ControlAttemptAddress attempt,ControlledWorkerIdentity? recordedWorker,CancellationToken token);
    Task ResetFreshAsync(ControlAttemptAddress predecessor,CancellationToken token);
}
public sealed class CaseControlException(int status,string code,string message):InvalidOperationException(message)
{public int Status{get;}=status;public string Code{get;}=code;}
