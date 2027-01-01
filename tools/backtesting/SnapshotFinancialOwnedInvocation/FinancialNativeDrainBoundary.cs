using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

namespace Ifm.SnapshotFinancialOwnedInvocation;

/// <summary>The immutable entry seal and the separately observed, quiescent exit-feed boundary.
/// A structurally valid boundary is not a financial reconciliation receipt.</summary>
public sealed record FinancialNativeDrainBoundary(
 string Contract, FinancialSealedSourceCut EntrySeal, WorkerV2FinalCut ActualDrainCut,
 long OriginalClockNanoseconds, Guid WorkerGeneration, Guid NativeTradeEpoch,
 Guid JournalEpoch, string SourceSessionId, string ContractId,
 ulong LastAcknowledgedOriginalRawOrdinal, ulong LastAcknowledgedApplySequence,
 Guid? LastActualSourceCausalFrameId);

public static class FinancialNativeDrainRules
{
 public static bool SameCut(WorkerV2FinalCut a, WorkerV2FinalCut b) =>
  a.BusinessUtc == b.BusinessUtc && a.FrameSequence == b.FrameSequence &&
  a.LastSourceId == b.LastSourceId && a.LastSourceOrdinal == b.LastSourceOrdinal &&
  a.NativeAcknowledgedSequence == b.NativeAcknowledgedSequence &&
  a.LastFrameKind == b.LastFrameKind && a.Sources.SequenceEqual(b.Sources);

 public static FinancialNativeDrainBoundary Copy(FinancialNativeDrainBoundary value) => value with
 {
  EntrySeal = value.EntrySeal with { Cut = value.EntrySeal.Cut is {} cut ? CopyCut(cut) : null },
  ActualDrainCut = CopyCut(value.ActualDrainCut)
 };

 public static WorkerV2FinalCut CopyCut(WorkerV2FinalCut value) => value with { Sources = value.Sources.ToArray() };

 public static void Require(FinancialOwnedSubject subject, Guid actualProducerEpoch,
  WorkerV2FinalCut expectedEntryCut, FinancialNativeDrainBoundary value,
  FinancialNativeDrainBoundary? previous = null)
 {
  if (value.Contract != "FinancialNativeDrainBoundary.v1" || value.EntrySeal.Subject != subject ||
   value.EntrySeal.Cut is not {} entry || !SameCut(entry, expectedEntryCut) ||
   value.WorkerGeneration != subject.ClockGeneration || value.JournalEpoch != subject.SourceJournalEpoch ||
   actualProducerEpoch == Guid.Empty || value.NativeTradeEpoch != actualProducerEpoch ||
   value.SourceSessionId != subject.SourceSessionId || value.ContractId != subject.Contract)
   throw new InvalidDataException("FINANCIAL.CONTROL.DRAIN_EXACT_ENTRY_AND_OWNERS_REQUIRED");

  var drain = value.ActualDrainCut;
  RequireCut(entry); RequireCut(drain);
  if (value.OriginalClockNanoseconds <= 0 ||
   DateTimeOffset.UnixEpoch.AddTicks(value.OriginalClockNanoseconds / 100 + (value.OriginalClockNanoseconds % 100 == 0 ? 0 : 1)) != drain.BusinessUtc ||
   drain.LastSourceOrdinal != checked((long)value.LastAcknowledgedOriginalRawOrdinal) ||
   drain.NativeAcknowledgedSequence != value.LastAcknowledgedApplySequence)
   throw new InvalidDataException("FINANCIAL.CONTROL.DRAIN_ACTUAL_CLOCK_AND_ACK_REQUIRED");
  if (value.LastAcknowledgedApplySequence > 0 &&
   (value.LastActualSourceCausalFrameId is null || value.LastActualSourceCausalFrameId == Guid.Empty))
   throw new InvalidDataException("FINANCIAL.CONTROL.DRAIN_CAUSAL_SOURCE_REQUIRED");
  RequireForward(entry, drain);
  if (previous is not null)
  {
   if (previous.EntrySeal.ActualSealReceipt != value.EntrySeal.ActualSealReceipt ||
    previous.OriginalClockNanoseconds > value.OriginalClockNanoseconds)
    throw new InvalidDataException("FINANCIAL.CONTROL.DRAIN_SEAL_OR_CLOCK_CHANGED");
   RequireForward(previous.ActualDrainCut, drain);
   if (SameCut(previous.ActualDrainCut, drain) &&
    (previous.OriginalClockNanoseconds != value.OriginalClockNanoseconds ||
     previous.LastActualSourceCausalFrameId != value.LastActualSourceCausalFrameId))
    throw new InvalidDataException("FINANCIAL.CONTROL.DRAIN_STABLE_CUT_CHANGED");
  }
 }

 static void RequireCut(WorkerV2FinalCut cut)
 {
  if (cut.FrameSequence < 0 || cut.LastSourceOrdinal < 0 || string.IsNullOrWhiteSpace(cut.LastFrameKind) ||
   cut.Sources.Length > 128 || cut.Sources.Any(s => string.IsNullOrWhiteSpace(s.SourceId) || s.Ordinal < 0) ||
   cut.Sources.Select(s => s.SourceId).Distinct(StringComparer.Ordinal).Count() != cut.Sources.Length ||
   cut.LastSourceOrdinal > 0 && (string.IsNullOrWhiteSpace(cut.LastSourceId) ||
    !cut.Sources.Any(s => s.SourceId == cut.LastSourceId && s.Ordinal == cut.LastSourceOrdinal)))
   throw new InvalidDataException("FINANCIAL.CONTROL.DRAIN_CUT_SHAPE");
 }

 static void RequireForward(WorkerV2FinalCut from, WorkerV2FinalCut to)
 {
  if (to.BusinessUtc < from.BusinessUtc || to.FrameSequence < from.FrameSequence ||
   to.LastSourceOrdinal < from.LastSourceOrdinal || to.NativeAcknowledgedSequence < from.NativeAcknowledgedSequence ||
   from.LastSourceId is not null && to.LastSourceId != from.LastSourceId ||
   from.Sources.Any(s => !to.Sources.Any(t => t.SourceId == s.SourceId && t.Ordinal >= s.Ordinal)))
   throw new InvalidDataException("FINANCIAL.CONTROL.DRAIN_REGRESSION");
 }
}
