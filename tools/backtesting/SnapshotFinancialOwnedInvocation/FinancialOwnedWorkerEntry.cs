using System.Reflection;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialOwnedInvocation;
public interface IFinancialOwnedCompositionFactory
{
 IFinancialWorkerLifetimeBoundary LifetimeBoundary{get;}
 IFinancialOwnedRuntimeAdapters Create(FinancialOwnedInvocationEnvelope envelope,SnapshotRuntimeProfileBinding profile,AttemptSupervisor originalOwner,IFinancialOwnedWorkerControl control);
}
/// <summary>Concrete worker CLI body; the final apphost statically supplies its qualified real composition factory, never a case-selected plugin.</summary>
public static class FinancialOwnedWorkerEntry
{
 public static async Task<int> RunAsync(string[] args,IFinancialOwnedCompositionFactory actualComposition)
 {
  if(args.Length!=4||args[0]!="--run"||File.Exists(args[3])||!Path.IsPathFullyQualified(args[3]))throw new ArgumentException("--run envelope.json exactSHA NEW-absolute-evidence.json");
  var input=WorkerV2Files.Read(Path.GetFullPath(args[1]),1048576);if(WorkerV2Files.Hash(input)!=args[2])throw new InvalidDataException("FINANCIAL.WORKER.ENVELOPE_PIN");var pin=new WorkerPinnedFile(Path.GetFullPath(args[1]),input.Length,args[2]);FinancialOwnedJoinEvidence? evidence=null;string? failure=null;var phase="Envelope";bool driverEntered=false;
  try{
   var envelope=WorkerV2Files.ReadJson<FinancialOwnedInvocationEnvelope>(pin.Path,1048576);FinancialOwnedEnvelope.Validate(envelope);WorkerV2Files.Within(envelope.Worker.ProtocolDirectory,args[3]);var json=EsDailySnapshotJson.CreateOptions();
   phase="Profile";var effect=JsonSerializer.Deserialize<EsDailyEffectPolicy>(WorkerV2Files.Read(envelope.Worker.EffectPolicy.Path,1048576),json)??throw new InvalidDataException("FINANCIAL.WORKER.EFFECT_POLICY");var manifest=JsonSerializer.Deserialize<SnapshotRuntimeProfileManifest>(WorkerV2Files.Read(envelope.Worker.ProfileManifest.Path,1048576),json)??throw new InvalidDataException("FINANCIAL.WORKER.PROFILE");var transport=manifest.TransportLimits??throw new InvalidDataException("FINANCIAL.WORKER.TRANSPORT_LIMITS");
   var profile=SnapshotRuntimeProfiles.Resolve(envelope.Worker.ProfileManifest,envelope.Worker.Profile,effect,new(transport.MaximumDepth,transport.MaximumSnapshotBytes,transport.MaximumCollectionCount));FinancialStartupIntentRules.Require(envelope,profile); // Unchanged and currently rejects financial activation.
   var boundary=actualComposition.LifetimeBoundary??throw new InvalidDataException("FINANCIAL.WORKER.ACTUAL_LIFETIME_BOUNDARY_REQUIRED");
   var package=new SnapshotConsumedPackage(envelope.Worker.Package,profile.Manifest.ProfileId,"BootstrapReady");FinancialPretradeAdmission? startupAdmission=null;AttemptSupervisor? owner=null;FinancialOwnedWorkerControl? control=null;FinancialWorkerLifetimeLease? lease=null;IDisposable? installed=null;
   try{
    package.RequireLoadedOwner(Assembly.GetEntryAssembly()!);package.RequireLoadedOwner(actualComposition.GetType().Assembly);package.RequireLoadedOwner(boundary.GetType().Assembly);package.RequireLoadedOwner(typeof(FinancialOwnedWorkerEntry).Assembly);
    var original=WorkerV2Files.ReadJson<AttemptBudgetIdentity>(envelope.Worker.OriginalBudget.Path,65536);owner=SnapshotRuntimeProfiles.CreateOwner(profile,original,_=>{});
    startupAdmission=FinancialPretradeAdmission.Open(envelope,profile);control=new FinancialOwnedWorkerControl(envelope,profile,owner,startupAdmission);lease=new(envelope.Subject,owner,control,package);
    installed=WorkerEpochProtocolScope.Install(control);_=control.RunCommandsAsync();phase="OwnedExecution";driverEntered=true;
    evidence=await FinancialOwnedInvocationDriver.RunAsync(pin,profile,owner,control,()=>actualComposition.Create(envelope,profile,owner,control),CancellationToken.None);
   }
   finally{try{
    if(lease is not null){
     bool released=false;string? lifetimeFailure=null;try{released=await lease.ReleaseAfterActualJoinAsync();}catch(Exception error){lifetimeFailure=error.ToString();}
     if(!released){
      // Retain a truthful intermediate failure before waiting. A failed/misbehaving retention owner cannot
      // make the CLI dispose or return while original physical effects remain unresolved.
      try{WorkerV2Files.WriteImmutable(Path.Combine(envelope.Worker.ProtocolDirectory,"financial-unjoined-worker-lifetime.json"),new{Schema="IFM.SP11c.FinancialUnjoinedWorkerLifetime.v1",Subject=envelope.Subject,Supervision=lease.OriginalSupervision,Failure=lifetimeFailure,FinancialReadiness=false});}catch(Exception error){lifetimeFailure=(lifetimeFailure??"")+"\nPreservation: "+error;}
      try{await boundary.RetainOriginalWorkerAsync(lease);}finally{await lease.WaitForActualReleaseAsync();}
     }
     startupAdmission?.Dispose();
    }else{
     if(control is not null)await control.DisposeAsync();
     if(owner is not null){if(owner.Snapshot() is{UnjoinedEffects:>0} or{OwnedExpectedWaits:>0})throw new InvalidOperationException("FINANCIAL.WORKER.CONSTRUCTOR_UNJOINED_WITHOUT_LEASE");owner.Dispose();}
     startupAdmission?.Dispose();package.Dispose();
    }
   }finally{ReleaseOriginalProtocolAfterJoin(installed,lease);}}
  }catch(Exception error){failure=error.ToString();if(failure.Length>16384)failure=failure[..16384];}
  var accepted=failure is null&&evidence is{EntriesSealed:true,FinancialReconciled:true,NativeStopped:true,PhysicalJoined:true,ResourcesRetained:false,Failure:null}&&evidence.Supervision is{Failure:null,UnjoinedEffects:0,OwnedExpectedWaits:0,CompletedFaultedEffects:0,UntrackedPhysicalEffects:false};
  WorkerV2Files.WriteImmutable(args[3],new{Schema="IFM.SP11c.FinancialWorkerEvidence.v1",Accepted=accepted,Phase=phase,DriverEntered=driverEntered,Failure=failure,Evidence=evidence,FinancialReadinessInferred=false});return accepted?0:2;
 }
 internal static void ReleaseOriginalProtocolAfterJoin(IDisposable? original,FinancialWorkerLifetimeLease? lease)
 {
  // Failure/retention keeps the SAME original protocol installed while any original
  // physical owner remains. Only the existing lease's actual-join release permits removal.
  if(original is not null&&(lease is null||lease.Released))original.Dispose();
 }
}
