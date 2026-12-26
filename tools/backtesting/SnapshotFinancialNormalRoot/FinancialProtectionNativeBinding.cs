using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialNormalRoot;

public sealed record FinancialActualProtectionNativePrefix(ulong OriginalRawOrdinal,ulong ActualApplySequence,
 Guid NativeTradeEpoch,long NativeTradeOrdinal,long OriginalJournalOrdinal,Guid FramesObservedId,long FramesObservedRevision,
 long EventNs,long AvailableNs,Guid ActualSourceReplayFrameId);
/// <summary>Authenticates current ownership and reads the actual retained prefix. Does not mutate a snapshot,
/// substitute raw/native coordinates, issue an order or turn component evidence into production qualification.</summary>
public static class FinancialProtectionNativeBinding
{
 public static FinancialActualProtectionNativePrefix RequireActualPrefix(FinancialProtectionNativeRecipe recipe,
  FinancialOwnedInvocationEnvelope envelope,SnapshotRuntimeProfileBinding profile,SnapshotFinancialClock clock,
  WorkerProcessIdentity actualNative,CaseOwnedResourceObservationScope actualScope,FinancialNativeSourceOwners source)
 {
  FinancialProtectionNativeResources.ValidateIdentity(recipe,envelope,profile);source.RequireActualClock(clock);
  var b=source.SourceBinding;
  if(b.RunId!=recipe.Subject.RunId||b.ControlGeneration!=recipe.Subject.ControlGeneration||b.WorkerGeneration!=recipe.WorkerGeneration||
   b.NativeTradeEpoch!=recipe.NativeTradeEpoch||b.Session!=recipe.SourceSession||b.JournalEpoch!=recipe.Subject.SourceJournalEpoch||
   b.MaximumFrames!=recipe.MaximumRawFrames||source.ReadLimits.MaximumFrames!=recipe.MaximumJournalFrames||b.MaximumCommandsPerFrame!=recipe.MaximumCommandsPerFrame||
   actualScope.RunId!=recipe.Subject.RunId||actualScope.Generation!=recipe.Subject.ControlGeneration||!WorkerV2Files.AuthenticateProcess(actualNative))
   throw new InvalidDataException("FINANCIAL.PROTECTION_NATIVE.ACTUAL_SOURCE_OR_PROCESS_SCOPE_MISMATCH");
  var observed=actualScope.Processes.SingleOrDefault(p=>p.ProcessId==actualNative.ProcessId&&p.StartedUtcTicks==actualNative.ProcessStartedUtcTicks);
  if(observed is null||!observed.RequiredAlive||observed.ExecutablePath!=actualNative.ExecutablePath||observed.ExecutableSha256!=actualNative.ExecutableSha256||
   !Path.GetFullPath(actualNative.ExecutablePath).Equals(Path.GetFullPath(recipe.NativeExecutable.Path),StringComparison.OrdinalIgnoreCase)||actualNative.ExecutableSha256!=recipe.NativeExecutable.Sha256)
   throw new InvalidDataException("FINANCIAL.PROTECTION_NATIVE.UNMONITORED_OR_WRONG_IMAGE");
  var frames=source.ObservedEpoch.Acknowledged;
  if(source.ObservedEpoch.HasUnconfirmedFrame||frames.IsDefaultOrEmpty||frames.Length>recipe.MaximumRawFrames||frames[^1].OriginalRawOrdinal!=recipe.RequiredPrefixRawOrdinal)
   throw new InvalidDataException("FINANCIAL.PROTECTION_NATIVE.ACTUAL_PREFIX_NOT_AT_DECLARED_CUT");
  var frame=frames.Single(x=>x.OriginalRawOrdinal==recipe.RequiredPrefixRawOrdinal);
  if(frame.EventNs!=recipe.RequiredSignalEventNs||frame.ActualSourceReplayFrameId is not{} frameId||frameId!=clock.ReplayFrameId||
   clock.GetTimestamp()!=frame.AvailableNs||frame.OriginalAssociations.Length!=1||frame.ActualApplySequence!=source.ObservedEpoch.LastObservedAcknowledgedSequence)
   throw new InvalidDataException("FINANCIAL.PROTECTION_NATIVE.ACTUAL_SIGNAL_OR_KNOWLEDGE_CUT_MISMATCH");
  var original=frame.OriginalAssociations[0];var committed=original.Committed;
  if(original.NativeEpoch!=recipe.NativeTradeEpoch||original.NativeOrdinal<=0||committed.Session!=recipe.SourceSession||committed.JournalEpoch!=recipe.Subject.SourceJournalEpoch||
   committed.Frame.SourceUnqualified||committed.Frame.Ordinal<=0||committed.FramesObservedId==Guid.Empty||committed.FramesObservedRevision<=0)
   throw new InvalidDataException("FINANCIAL.PROTECTION_NATIVE.ACTUAL_COMMITTED_ORIGINAL_REQUIRED");
  return new(frame.OriginalRawOrdinal,frame.ActualApplySequence,original.NativeEpoch,original.NativeOrdinal,committed.Frame.Ordinal,
   committed.FramesObservedId,committed.FramesObservedRevision,frame.EventNs,frame.AvailableNs,frameId);
 }
}
