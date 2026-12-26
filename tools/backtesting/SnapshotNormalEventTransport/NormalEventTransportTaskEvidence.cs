namespace Ifm.SnapshotNormalEventTransport;
public sealed record NormalEventTaskEvidence(int? ActualTaskId,string Status,string? ActualFault);
/// <summary>Read-only bounded task facts; never synthesizes transport progress or settles deliveries.</summary>
public static class NormalEventTransportTaskEvidence
{
 public static NormalEventTaskEvidence Capture(Task? actual)
 {
  var failure=actual?.Exception?.ToString();
  return new(actual?.Id,actual?.Status.ToString()??"NotConstructed",failure is{Length:>8192}?failure[..8192]:failure);
 }
 public static void RequireNoActualFault(Task? loop,IReadOnlyList<Task>? dispatchers)
 {
  var failed=loop?.IsFaulted==true?loop:dispatchers?.FirstOrDefault(t=>t.IsFaulted);
  if(failed is not null)throw new InvalidOperationException("NORMAL.EVENT.TRANSPORT.ACTUAL_TASK_FAULT",failed.Exception);
 }
}
