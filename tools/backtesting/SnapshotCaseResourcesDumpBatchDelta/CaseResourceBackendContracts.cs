using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using System.Text.Json.Nodes;
namespace TomasAI.IFM.Application.Backtesting.CaseResources;
/// <summary>Backend-owned runtime configuration. Secrets must never be serialized into portable case/evidence.</summary>
public sealed class CaseResourceBackendOptions
{
 public required string PostgresAdministratorConnectionString { internal get; init; }
 public required string ExpectedPostgresSystemIdentifier { get; init; }
 public required string PrivateInfrastructureRoot { get; init; }
 public required string ExpectedPostgresDataDirectory { get; init; }
 public required string InfrastructureMarkerPath { get; init; }
 public required string InfrastructureMarkerSha256 { get; init; }
 public required string PostgresHbaFile { get; init; }
 public required string InitialPostgresHbaSha256 { get; init; }
 public required string PostgresDumpExecutable { get; init; }
 public required string PostgresDumpExecutableSha256 { get; init; }
 public required string PostgresRestoreExecutable { get; init; }
 public required string PostgresRestoreExecutableSha256 { get; init; }
 public required string NatsExecutable { get; init; }
 public required string NatsExecutableSha256 { get; init; }
 public required string ConsoleSignalExecutable { get; init; }
 public required string ConsoleSignalExecutableSha256 { get; init; }
 public required CaseResourceProcessPin[] ConsoleSignalClosedDependencies { get; init; }
 public required Action<string,string,string> AuthorizeAccess { get; init; }
 public required Action<string,string,string> AuthorizeInfrastructureCleanupAccess { get; init; }
 public required Action<System.Diagnostics.Process> SuperviseInfrastructureProcess { get; init; }
 public CaseOwnedProcessIdentity? PostgresProcessIdentity {get;init;}
 public Action<System.Diagnostics.Process>? SuperviseOwnedHelperProcess {get;init;}
 /// <summary>Actual backend launch receipt; remains valid when a short-lived optional helper has already exited.</summary>
 public Action<CaseOwnedProcessIdentity>? SuperviseOwnedHelperIdentity {get;init;}
 public Func<CaseResourcePlan,IReadOnlyList<string>>? AdditionalOriginalPathsForPlan {get;init;}
 public Func<CaseResourcePlan,long>? RemainingMandatoryOriginalBytesForPlan {get;init;}
 public int? RuntimeConnectionLimit {get;init;}
 public Func<CaseResourcePlan,int>? RuntimeConnectionLimitForPlan {get;init;}
 public Func<CaseResourcePlan,CaseBackendResourceSelection>? ResourcesForPlan {get;init;}
 public TimeSpan PhysicalTimeout { get; init; }=TimeSpan.FromSeconds(30);
 public override string ToString()=>"Backend-owned PG/NATS credentials (redacted)";
}
public sealed record CaseOwnedNatsIdentity(int ProcessId,long StartedUtcTicks,string ExecutablePath,string ExecutableSha256,string ServerId,string ConfigPath,string ConfigSha256);
public sealed record CaseResourceBackendReceipt(int Version,CaseResourceClaim Claim,string PostgresSystemIdentifier,string PostgresDatabase,string RuntimePrincipal,string NatsAccount,CaseOwnedNatsIdentity? NatsProcessIdentity,string RuntimeSecretFile,string GenerationMetadataFile,string[] ObservedReceiptFiles);
public sealed record CaseBackendResourceSelection(int Version,string ProfileId,string ProfileManifestSha256,bool RequiresNats);
public sealed record CaseBackendSelectionReceipt(int Version,CaseResourceClaim Claim,CaseBackendResourceSelection Selection);
public sealed record CaseNonFinancialEffectProof(int Version,Guid RunId,long Generation,string RequestSha256,string TargetRegistrySha256,string ProfileManifestSha256,
 bool ExecutableFinancialCredentialsBound,bool FinancialAdapterBound,long FinancialEffectAttempts,long FinancialMutationsObserved,string FinancialStateBeforeSha256,string FinancialStateAfterSha256);
public sealed record CaseResourceRetirementEvidence(string ManifestPath,string ManifestSha256);
public sealed record CaseResourceOriginalPin(string Role,string Path,long Bytes,string Sha256);
public sealed record CaseResourcePreservationManifest(int Version,Guid RunId,long Generation,string RequestSha256,string TargetRegistrySha256,bool AdmissionClosed,bool WorkerJoined,bool FinancialReconciled,string[] PendingObligations,CaseResourceOriginalPin[] Originals,bool NoBusinessAdmission=false);
public sealed record CaseResourceBackendObservation(int Version,Guid RunId,long Generation,string RequestSha256,string TargetRegistrySha256,string Step,string Outcome,string PostgresSystemIdentifier,JsonObject Facts);

public sealed record CaseResourceProcessPin(string Path,long Bytes,string Sha256);

[method:System.Text.Json.Serialization.JsonConstructor]
public sealed record CaseOwnedProcessIdentity(int ProcessId,long StartedUtcTicks,string ExecutablePath,string ExecutableSha256,bool RequiredAlive=true){public CaseOwnedProcessIdentity(int pid,long ticks,string path,string sha):this(pid,ticks,path,sha,true){}}
public sealed record CaseOwnedResourceObservationScope(Guid RunId,long Generation,CaseOwnedProcessIdentity[] Processes,TomasAI.IFM.Application.Backtesting.CaseSupervision.OwnedDiskScope[] DiskScopes,long RemainingMandatoryOriginalBytes,bool NatsAdministrationAvailable=false);
