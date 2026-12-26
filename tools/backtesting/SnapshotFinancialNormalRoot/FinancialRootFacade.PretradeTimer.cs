namespace Ifm.SnapshotFinancialNormalRoot;
public sealed record FinancialPretradeClockExercise(Guid ActualFrameId,long OriginalNs,long ClockOrderingTie,long BeforeInvocations,long AfterInvocations,long BeforeCompleted,long AfterCompleted,ulong UnchangedNativeApplySequence,ulong UnchangedRawPrefix);
public sealed partial class FinancialRootFacade
{
 public async Task<FinancialPretradeClockExercise> ExerciseActualPretradeMonitorClockAsync(long clockOrderingTie,CancellationToken token)
 {
  RequireOriginalPretrade();await RequireActualFinancialFrameWorkAsync(token);var source=actualNativeSourceOwners??throw new InvalidOperationException("PRETRADE.CLOCK.ACTUAL_SOURCE_REQUIRED");
  var acknowledged=source.ObservedEpoch.Acknowledged.LastOrDefault()??throw new InvalidOperationException("PRETRADE.CLOCK.ACTUAL_PREFIX_REQUIRED");var before=paper?.ReadSnapshotMonitorClockDiagnostics()??throw new InvalidOperationException("PRETRADE.CLOCK.ACTUAL_MONITOR_REQUIRED");var ns=clock.GetTimestamp();var frame=clock.ReplayFrameId??throw new InvalidOperationException("PRETRADE.CLOCK.ACTUAL_FRAME_REQUIRED");
  WriteReadinessDiagnostic("before-monitor");await clock.AdvanceAndDrainAsync(ns,clockOrderingTie,token);WriteReadinessDiagnostic("after-monitor");captureReadinessAtScope=true;var after=paper.ReadSnapshotMonitorClockDiagnostics();
  if(clock.GetTimestamp()!=ns||clock.ReplayFrameId!=frame||!ReferenceEquals(acknowledged,source.ObservedEpoch.Acknowledged.LastOrDefault())||source.ObservedEpoch.HasUnconfirmedFrame||after.Invocations!=before.Invocations+1||after.Completed!=before.Completed+1)throw new InvalidOperationException("PRETRADE.CLOCK.ACTUAL_CALLBACK_JOIN_AND_UNCHANGED_SOURCE_REQUIRED");
  RequireOriginalPretrade();return new(frame,ns,clockOrderingTie,before.Invocations,after.Invocations,before.Completed,after.Completed,acknowledged.ActualApplySequence,acknowledged.OriginalRawOrdinal);
 }
}
