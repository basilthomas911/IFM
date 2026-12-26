using Ifm.SnapshotFinancialNativeJournal;
using Ifm.SnapshotFinancialProtection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace Ifm.SnapshotFinancialComposition;

/// <summary>Concrete source/protection composition. Does not launch native, initialize paper, start monitors or admit a profile.</summary>
public sealed class FinancialNativeSourceOwners:IDisposable
{
 readonly IReplayMarketEpoch actualNative;readonly SnapshotFinancialClock clock;readonly NativeJournalBinding binding;
 readonly IEsDailyBoundedOriginalJournalReader originals;readonly ActualNativeJournalWriter writer;
 bool disposed;
 public ObservedNativeJournalEpoch ObservedEpoch{get;}
 // Both consumers MUST receive this same object: replacing either loses the Apply/commit/ACK association.
 public IReplayMarketEpoch NativeEpoch=>ObservedEpoch;
 public IEsDailyOrderedSourceConsumer OrderedSourceConsumer=>ObservedEpoch;
 public EsDailyJournalReadLimits ReadLimits=>originals.Limits;
 public NativeJournalBinding SourceBinding=>binding;
 public void RequireActualNativeOwner(IReplayMarketEpoch expected)
 {if(!ReferenceEquals(actualNative,expected))throw new InvalidDataException("FINANCIAL.COMPOSITION.ORIGINAL_NATIVE_OWNER_REPLACED");}
 public void RequireActualClock(SnapshotFinancialClock actualClock)
 {if(!ReferenceEquals(clock,actualClock))throw new InvalidDataException("FINANCIAL.COMPOSITION.ORIGINAL_CLOCK_REPLACED");}
 public FinancialNativeSourceOwners(SnapshotFinancialClock clock,IReplayMarketEpoch actualNative,
  NativeJournalBinding binding,EsDailyNativeSessionIngress actualIngress,EsDailySessionDefinition activatedSource,
  IEsDailyBoundedOriginalJournalReader originals,WorkerPinnedFile calibrationPin,string allowedInputRoot,
  string actualOriginalSourceSha256,int maximumCalibrationBytes,int maximumCalibrationRows)
 {
  ArgumentNullException.ThrowIfNull(clock);ArgumentNullException.ThrowIfNull(actualNative);ArgumentNullException.ThrowIfNull(actualIngress);
  ArgumentNullException.ThrowIfNull(activatedSource);ArgumentNullException.ThrowIfNull(originals);
  RequireSourceBinding(clock,binding,activatedSource,originals.Limits);
  this.actualNative=actualNative;this.clock=clock;this.binding=binding;this.originals=originals;
  var calibration=new HeldNativeFactCalibration(calibrationPin,allowedInputRoot,binding,actualOriginalSourceSha256,maximumCalibrationBytes,maximumCalibrationRows);
  var cursor=new EsDailyBoundedExitFrameCursor(originals,binding.Session,binding.JournalEpoch);
  try
  {
   writer=new(actualIngress,activatedSource,cursor,calibration);
   ObservedEpoch=new(actualNative,clock,binding,writer);
  }
  catch{cursor.Dispose();calibration.Dispose();throw;}
 }
 public static void RequireSourceBinding(SnapshotFinancialClock clock,NativeJournalBinding binding,
  EsDailySessionDefinition activatedSource,EsDailyJournalReadLimits limits)
 {
  limits.Validate();
  if(clock.RunId!=binding.RunId||clock.Generation!=binding.WorkerGeneration||activatedSource.Id!=binding.Session||
   activatedSource.Activation.SourceEpoch!=binding.JournalEpoch||!activatedSource.Activation.CaptureOnly||
   activatedSource.Revision<=0||binding.MaximumFrames is <1 or >1000000)
   throw new InvalidDataException("FINANCIAL.COMPOSITION.EXACT_CLOCK_SOURCE_AND_READ_LIMITS_REQUIRED");
 }
 /// <summary>Call only after the real prefix was ACKed/committed and the real paper monitor was installed.
 /// The returned admission still acquires and verifies the actual paper/timer/source leases; construction is not readiness.</summary>
 public IEsDailySnapshotProtectionAdmission CreateProtectionAdmissionAfterCommittedPrefix(EsDailyReplayExecutionBinding replay,EsDailyPaperOwner paper)
 {
  ObjectDisposedException.ThrowIf(disposed,this);ArgumentNullException.ThrowIfNull(replay);ArgumentNullException.ThrowIfNull(paper);
  if(!ReferenceEquals(replay.Clock,clock)||!ReferenceEquals(replay.Scheduler,clock)||replay.RunId!=binding.RunId)
   throw new InvalidDataException("FINANCIAL.COMPOSITION.SECOND_CLOCK_FORBIDDEN");
  if(ObservedEpoch.HasUnconfirmedFrame||!ObservedEpoch.Acknowledged.Any(x=>x.OriginalAssociations.Length>0))
   throw new InvalidDataException("FINANCIAL.COMPOSITION.ACTUAL_ACKED_ORIGINAL_PREFIX_REQUIRED");
  replay.BindSnapshotSource(binding.Session,binding.JournalEpoch,originals.Limits);
  return FinancialProtectionBindings.Create(clock,binding.RunId,binding.WorkerGeneration,paper,binding.Session,
   binding.JournalEpoch,originals,originals.Limits.MaximumFrames);
 }
 public void Dispose()
 {
  if(disposed)return;
  // An unconfirmed frame deliberately prevents disposing native, cursor and held calibration.
  ObservedEpoch.Dispose();writer.Dispose();disposed=true;
 }
}
