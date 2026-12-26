using System.Diagnostics;
using Ifm.FinancialPretradeController;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialLifecycleLaunch;
/// <summary>Same genuine completed-prefix evidence as the existing pretrade route; no timer/heartbeat progress.</summary>
public sealed class FinancialLifecyclePreparedProgress(FinancialOwnedInvocationEnvelope envelope)
{
 public static void RequireRange(PretradeSourceProgress value,int prefix,int total,bool lifecycleStarted)
 {
  var raw=value.Progress.Cut?.LastSourceOrdinal??0;
  if(prefix<1||total<=prefix||total>PretradeProgressPublication.MaximumDeclaredPrefixRecords||raw<1||raw>total||
   (raw<=prefix?value.Progress.Phase!=AttemptSupervisor.FixturePreparationPhase:!lifecycleStarted||value.Progress.Phase!="FinancialLifecycle"))
   throw new InvalidDataException("FINANCIAL.LIFECYCLE.PROGRESS_PHASE_OR_SOURCE_RANGE");
 }

 readonly WorkerReadOnlyControllerFence fence=new(envelope.Worker.Subject);AttemptSupervisor? original;long lastFrame,lastRaw,lastPublished;ulong lastAck;
 public void Report(AttemptSupervisor owner,Guid frame,WorkerV2FinalCut cut,WorkerPinnedFile completion)
 {
  if(owner.Identity.RunId!=envelope.Subject.RunId||owner.Identity.Generation!=envelope.Subject.ControlGeneration||owner.Identity.StartOperationId!=envelope.Worker.Subject.StartOperationId||original is not null&&!ReferenceEquals(original,owner))throw new InvalidDataException("FINANCIAL.LIFECYCLE.PROGRESS_ORIGINAL_OWNER_REQUIRED");original=owner;owner.RequireAdmission();fence.Require(envelope.Worker.ControllerEpoch,envelope.Worker.ControllerId,true);
  var value=new PretradeSourceProgress(1,new(1,envelope.Subject.RunId,envelope.Subject.ControlGeneration,envelope.Worker.WorkerToken,envelope.Worker.ControllerEpoch,cut.FrameSequence,owner.Snapshot().Phase,cut),frame,WorkerV2Files.CurrentProcess(),completion,true);PretradeSourceProgressRules.Require(value,envelope.Subject.RunId,envelope.Subject.ControlGeneration,envelope.Worker.WorkerToken,envelope.Worker.ControllerEpoch,value.Actual,envelope.Worker.MutableDirectory,true);
  if(cut.FrameSequence<=lastFrame||cut.LastSourceOrdinal<=lastRaw||cut.NativeAcknowledgedSequence<=lastAck)throw new InvalidDataException("FINANCIAL.LIFECYCLE.PROGRESS_DUPLICATE_OR_REGRESSION");owner.ObserveProgress("PreparedNativeInputAcknowledged",cut.FrameSequence);lastFrame=cut.FrameSequence;lastRaw=cut.LastSourceOrdinal;lastAck=cut.NativeAcknowledgedSequence;
  var now=Stopwatch.GetTimestamp();if(lastPublished!=0&&Stopwatch.GetElapsedTime(lastPublished,now)<TimeSpan.FromSeconds(1))return;
  PretradeProgressPublication.Publish(envelope.Worker.ProtocolDirectory,value);lastPublished=now;
 }
}

