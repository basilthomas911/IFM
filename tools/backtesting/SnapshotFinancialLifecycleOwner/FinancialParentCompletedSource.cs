using System.Text.Json;
using Ifm.FinancialPretradeController;
using Ifm.SnapshotFinancialLifecycleLaunch;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialLifecycleOwner;
public sealed record FinancialParentSourceCompletion(WorkerV2FinalCut Cut,WorkerPinnedFile OriginalSeal,WorkerPinnedFile OriginalCompletedFrame);
/// <summary>Original EOF/completed-frame observation only. Never publishes synthetic worker progress or grants business permission.</summary>
public static class FinancialParentCompletedSource
{
 public static FinancialParentSourceCompletion? Read(FinancialOwnedInvocationEnvelope envelope,WorkerProcessIdentity actual,Guid expectedRun,long expectedGeneration,Guid expectedController,long expectedEpoch,int prefix,int total)
 {
  if(expectedRun==Guid.Empty||expectedGeneration<1||expectedController==Guid.Empty||expectedEpoch<1||envelope.Subject.RunId!=expectedRun||envelope.Subject.ControlGeneration!=expectedGeneration||envelope.Worker.Subject.RunId!=expectedRun||envelope.Worker.Subject.Generation!=expectedGeneration||envelope.Worker.ControllerId!=expectedController||envelope.Worker.ControllerEpoch!=expectedEpoch)
   throw new InvalidDataException("FINANCIAL.PARENT.ORIGINAL_COMPLETION_SUBJECT_REQUIRED");
  var path=WorkerV2Files.Within(envelope.Worker.MutableDirectory,Path.Combine(envelope.Worker.MutableDirectory,"prepared-csharp-wave-seal.json"));
  if(!File.Exists(path))return null;
  var bytes=WorkerV2Files.Read(path,16384);using var document=JsonDocument.Parse(bytes);var root=document.RootElement;
  var cut=root.GetProperty("Cut").Deserialize<WorkerV2FinalCut>(WorkerV2Files.Json)??throw new InvalidDataException("FINANCIAL.PARENT.EOF_CUT_REQUIRED");
  if(root.GetProperty("Contract").GetString()!="FinancialPreparedCSharpWaveSeal.v1"||root.GetProperty("Subject").Deserialize<FinancialOwnedSubject>(WorkerV2Files.Json)!=envelope.Subject||root.GetProperty("SourceClassification").GetString()!="SyntheticControlled.CSharpPreparedSource"||root.GetProperty("Failed").GetBoolean()||root.GetProperty("StrategyReplayAllowed").GetBoolean()||root.GetProperty("Attempted").GetInt32()<1||root.GetProperty("Attempted").GetInt32()>4096||root.GetProperty("Attempted").GetInt32()!=root.GetProperty("Completed").GetInt32()||cut.LastSourceOrdinal!=total||cut.NativeAcknowledgedSequence!=(ulong)total||cut.LastFrameKind!="PreparedCSharpWaveBoundary")
   throw new InvalidDataException("FINANCIAL.PARENT.ACTUAL_COMPLETE_SOURCE_REQUIRED");
  var ownership=FinancialLifecycleLaunchRules.Read<JsonElement>(Pin(Path.Combine(envelope.Worker.ProtocolDirectory,"financial-worker-ownership.json")),1048576);
  if(ownership.GetProperty("Contract").GetString()!="FinancialOwnedWorker.v1"||ownership.GetProperty("Subject").Deserialize<FinancialOwnedSubject>(WorkerV2Files.Json)!=envelope.Subject||ownership.GetProperty("WorkerToken").GetGuid()!=envelope.Worker.WorkerToken||ownership.GetProperty("Actual").Deserialize<WorkerProcessIdentity>(WorkerV2Files.Json)!=actual)
   throw new InvalidDataException("FINANCIAL.PARENT.ORIGINAL_COMPLETION_OWNER_REQUIRED");
  var frame=PretradeSourceProgressRules.FrameId(envelope.Subject.RunId,envelope.Subject.ControlGeneration,cut.FrameSequence);
  var completion=Pin(WorkerV2Files.Within(envelope.Worker.MutableDirectory,Path.Combine(envelope.Worker.MutableDirectory,"aggregate-publications","actual-completed-source-frame-"+frame.ToString("N")+".json")));
  // Local adapter for the existing strict actual-frame validator, not a child
  // publication, progress heartbeat or entry-admission witness.
  var validationCut=cut with{LastFrameKind="ActualFinancialSourceBoundary"};
  var validation=new PretradeSourceProgress(1,new(1,envelope.Subject.RunId,envelope.Subject.ControlGeneration,envelope.Worker.WorkerToken,envelope.Worker.ControllerEpoch,cut.FrameSequence,"FinancialLifecycle",validationCut),frame,actual,completion,true);
  PretradeSourceProgressRules.Require(validation,envelope.Subject.RunId,envelope.Subject.ControlGeneration,envelope.Worker.WorkerToken,envelope.Worker.ControllerEpoch,actual,envelope.Worker.MutableDirectory,true);
  FinancialLifecyclePreparedProgress.RequireRange(validation,prefix,total,true);
  return new(cut,new(path,bytes.Length,WorkerV2Files.Hash(bytes)),completion);
 }
 public static void BeginCleanupOnly(AttemptSupervisor original)
 {
  // Never clear a failure, recreate a budget, reset phase time or accept EOF late.
  original.RequireAdmission();original.SealAdmission("FINANCIAL.PARENT.SOURCE_COMPLETE_CLEANUP_ONLY");original.BeginCleanup();RequireCleanupWait(original);
 }
 public static void RequireCleanupWait(AttemptSupervisor original)
 {original.Check();original.CleanupToken.ThrowIfCancellationRequested();if(original.Snapshot().Failure is{} failure)throw new SupervisionException(failure.Code);}
 static WorkerPinnedFile Pin(string path){var bytes=WorkerV2Files.Read(path,8388608);return new(Path.GetFullPath(path),bytes.Length,WorkerV2Files.Hash(bytes));}
}
