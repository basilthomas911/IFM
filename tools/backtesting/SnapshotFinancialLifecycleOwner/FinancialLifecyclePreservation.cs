using System.Text.Json;
using Ifm.FinancialPretradeInfrastructure;
using Ifm.SnapshotFinancialLifecycleLaunch;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialLifecycleOwner;
public static class FinancialLifecyclePreservation
{
 public static async Task<FinancialLifecyclePreserved> PreserveAsync(FinancialPretradeW04Resources resources,ControlAttemptAddress at,FinancialOwnedInvocationEnvelope envelope,WorkerPinnedFile resultPin,WorkerPinnedFile joinPin,long retentionBytes,CancellationToken token)
 {
  var plan=resources.Plan(at);var target=plan.Validate();foreach(var pin in new[]{resultPin,joinPin}){WorkerV2Files.Within(target.MutableDirectory,pin.Path);WorkerV2Files.Verify(pin);}
  var result=FinancialLifecycleLaunchRules.Read<FinancialLifecycleWorkerResult>(resultPin);var actual=FinancialLifecycleResultRules.Require(result,envelope.Subject);var reconciliation=actual.Reconciliation!;
  var joined=FinancialLifecycleLaunchRules.Read<JsonElement>(joinPin,65536);var worker=joined.GetProperty("Actual").Deserialize<WorkerProcessIdentity>(WorkerV2Files.Json)??throw new InvalidDataException("FINANCIAL.LIFECYCLE.ACTUAL_WORKER_REQUIRED");
  if(envelope.Subject.RunId!=at.RunId||envelope.Subject.ControlGeneration!=at.Generation||joined.GetProperty("Contract").GetString()!="FinancialLifecycleOsJoin.v1"||!joined.GetProperty("Joined").GetBoolean()||joined.GetProperty("ExitCode").GetInt32()!=0||WorkerV2Files.IsAlive(worker))throw new InvalidDataException("FINANCIAL.LIFECYCLE.PRESERVE_ACTUAL_JOIN_REQUIRED");
  var q=FinancialLifecycleLaunchRules.Read<FinancialRuntimeQualificationReceipt>(Pin(Path.Combine(envelope.Worker.MutableDirectory,"actual-run-qualification.json")),1048576);FinancialRuntimeQualification.Require(FinancialLifecycleLaunchRules.Profile(envelope),envelope,Pin(Path.Combine(envelope.Worker.MutableDirectory,"actual-run-qualification.json")),FinancialQualificationUse.RetainedPackageEvidence);
  if(q.Prepared.ActualProducerEpoch!=reconciliation.ActualDrainBoundary!.NativeTradeEpoch||WorkerV2Files.IsAlive(q.Prepared.NativeProcess))throw new InvalidDataException("FINANCIAL.LIFECYCLE.ORIGINAL_NATIVE_JOIN_REQUIRED");
  var directory=Path.Combine(resources.RuntimeRoot,"preserved",at.RunId.ToString("N"));CaseOwnedResourceBackend.EnsurePrivateDirectory(directory);var originals=new List<CaseResourceOriginalPin>();long total=0;
  WorkerPinnedFile Copy(string role,string name,WorkerPinnedFile source){WorkerV2Files.Verify(source);token.ThrowIfCancellationRequested();if(source.Bytes is <1 or >134217728||(total=checked(total+source.Bytes))>retentionBytes)throw new InvalidDataException("FINANCIAL.LIFECYCLE.RETENTION_BOUND");var raw=WorkerV2Files.Read(source.Path,134217728);var p=Path.Combine(directory,name);WorkerV2Files.WriteImmutableBytes(p,raw);var pin=new WorkerPinnedFile(p,raw.Length,WorkerV2Files.Hash(raw));originals.Add(new(role,pin.Path,pin.Bytes,pin.Sha256));return pin;}
  // This public existing observer binds original private DB/system/administrator/runtime principal,
  // checks zero runtime sessions and child absence, and reads ALL user tables in one read-only transaction.
  var db=await resources.ObserveJoinedDatabaseAsync(at,worker,Path.Combine(directory,"actual-owned-database.json"),token);if((total+=db.Bytes)>retentionBytes)throw new InvalidDataException("FINANCIAL.LIFECYCLE.RETENTION_BOUND");originals.Add(new("FinancialJournal",db.Path,db.Bytes,db.Sha256));originals.Add(new("RequiredProjections",db.Path,db.Bytes,db.Sha256));
  Copy("FinancialBalances","actual-financial-readback.json",reconciliation.ActualFinancialReadback);Copy("CapacityAndAuthority","actual-current-run-qualification.json",Pin(Path.Combine(envelope.Worker.MutableDirectory,"actual-run-qualification.json")));Copy("CapacityAndAuthority","actual-startup-inspection.json",q.Inspection);Copy("Subscriptions","actual-native-protection-admission.json",q.Prepared.ActualProtectionAdmission);Copy("WorkerFinalization","actual-worker-result.json",resultPin);Copy("WorkerFinalization","actual-os-join.json",joinPin);
  var resource=FinancialLifecycleLaunchRules.Read<FinancialOwnedResourceRecipe>(envelope.FinancialResourceRecipe,1048576);WorkerV2Files.Within(target.MutableDirectory,resource.BrokerLedgerDirectory);var ledger=Path.Combine(resource.BrokerLedgerDirectory,"emulator-ledger.json");if(!File.Exists(ledger))throw new InvalidDataException("FINANCIAL.LIFECYCLE.ORIGINAL_BROKER_LEDGER_REQUIRED");Copy("BrokerCheckpoint","actual-emulator-ledger.json",Pin(ledger));
  var manifest=new CaseResourcePreservationManifest(2,at.RunId,at.Generation,at.SubmittedRequestSha256,plan.TargetRegistrySha256,true,true,true,[],originals.ToArray());var path=Path.Combine(directory,"preservation-manifest.json");WorkerV2Files.WriteImmutable(path,manifest);return new(new(path,WorkerV2Files.Hash(File.ReadAllBytes(path))),reconciliation.ActualFinancialReadback);
 }
 static WorkerPinnedFile Pin(string path)=>new(Path.GetFullPath(path),new FileInfo(path).Length,WorkerV2Files.Hash(File.ReadAllBytes(path)));
}
