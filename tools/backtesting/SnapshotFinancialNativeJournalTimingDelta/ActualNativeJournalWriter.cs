using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace Ifm.SnapshotFinancialNativeJournal;

/// <summary>Uses real actor ingress and bounded original reads. Construction does not start a host or confer financial authority.</summary>
public sealed class ActualNativeJournalWriter: IOriginalNativeJournalWriter,IDisposable
{
 readonly TomasAI.IFM.Application.Backtesting.Replay.ReplayStageTimings physical=new();public TomasAI.IFM.Application.Backtesting.Replay.ReplayStageTimingSnapshot PhysicalTimings=>physical.Snapshot();
 readonly EsDailyNativeSessionIngress ingress;readonly EsDailySessionDefinition sourceOwner;
 readonly HeldNativeFactCalibration calibration;readonly EsDailyBoundedExitFrameCursor originals;
 readonly object gate=new();bool writing,disposed;
 public ActualNativeJournalWriter(EsDailyNativeSessionIngress ingress,EsDailySessionDefinition actualActivatedSource,
  EsDailyBoundedExitFrameCursor originals,HeldNativeFactCalibration calibration)
 {
  if(!actualActivatedSource.Activation.CaptureOnly||actualActivatedSource.Revision<=0||actualActivatedSource.Id!=originals.Session||
   actualActivatedSource.Activation.SourceEpoch!=originals.Epoch||
   actualActivatedSource.NativeFactCalibrationReceiptSha256 is{} prior&&prior!=calibration.ReceiptSha256||
   actualActivatedSource.LastOrdinal>0&&actualActivatedSource.NativeFactCalibrationReceiptSha256 is null)
   throw new InvalidDataException("NATIVE.JOURNAL.ACTUAL_ACTIVATED_SOURCE_REQUIRED");
  physical.Enable();this.ingress=ingress;sourceOwner=actualActivatedSource;this.originals=originals;this.calibration=calibration;
 }
 public async ValueTask<IReadOnlyList<EsDailyCommittedExitFrame>> AppendAndLocateAsync(ReplayMarketFrame actualAppliedInput,IReadOnlyList<GenerateFuturesItiSignalCommand> sources,CancellationToken token)
 {
  lock(gate){ObjectDisposedException.ThrowIf(disposed,this);if(writing)throw new InvalidOperationException("NATIVE.JOURNAL.CONCURRENT_WRITER");writing=true;}
  try{
  var atr=calibration.ReadOriginalRawOrdinal(actualAppliedInput.Ordinal);
  var declared=sources.Select(_=>new EsDailyIndicatorEvidence{Atr14=atr}).ToArray();
  using(var timing=physical.BeginOwner(physical.RegisterOwner("ActualNormalIngress"))){await ingress.ForwardFactsOnlyAsync(sourceOwner,sources,declared,calibration.ReceiptSha256,token).ConfigureAwait(false);timing.Succeed();}
  using(var timing=physical.BeginOwner(physical.RegisterOwner("ActualBoundedOriginalRead"))){await originals.ReadAsync(token).ConfigureAwait(false);timing.Succeed();}
  return sources.Select(source=>originals.FindOriginalNative(source.SourceCursor!.Epoch,source.SourceCursor.Ordinal,
   (source.EsDailyInputs?.Observation??source.MorningObservation)!.EventTimestampNanoseconds)
    ??throw new InvalidDataException("NATIVE.JOURNAL.ACTUAL_COMMITTED_ORIGINAL_NOT_FOUND")).ToArray();
  }finally{lock(gate)writing=false;}
 }
 public void Dispose(){lock(gate){if(disposed)return;if(writing)throw new InvalidOperationException("NATIVE.JOURNAL.WRITER_NOT_JOINED");disposed=true;originals.Dispose();calibration.Dispose();}}
}
