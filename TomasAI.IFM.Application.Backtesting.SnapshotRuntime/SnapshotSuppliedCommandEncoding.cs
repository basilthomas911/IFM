using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
public sealed record SnapshotEncodedSuppliedCommand(EvaluateEsDailyStrategySnapshotCommand Command,byte[] CanonicalBytes,int SnapshotJsonBytes,int SnapshotCanonicalBytes);
/// <summary>Shared technical representation limits only; never readiness, eligibility or economic evaluation.</summary>
public static class SnapshotSuppliedCommandEncoding
{
 public static SnapshotEncodedSuppliedCommand Encode(EsDailyStrategySnapshot snapshot,EsDailyClockMapping clock,string invocationId,EsDailyCanonicalLimits limits)
 {
  ArgumentNullException.ThrowIfNull(snapshot);var json=EsDailySnapshotJson.CreateOptions();var snapshotJson=JsonSerializer.SerializeToUtf8Bytes(snapshot,json);
  if(snapshotJson.Length>limits.MaxBytes)throw new InvalidDataException("SNAPSHOT.SUPPLIED.SNAPSHOT_BYTE_BOUND");
  var snapshotCanonical=EsDailyCanonical.Encode(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(snapshot,json)),limits);
  var command=new EvaluateEsDailyStrategySnapshotCommand(new("EvaluateEsDailyStrategySnapshotCommand"),snapshot,snapshot.PriorContext?.Value??new(),clock,invocationId);
  var bytes=EsDailyCanonical.Encode(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(command,json)),limits);
  return new(command,bytes,snapshotJson.Length,snapshotCanonical.Length);
 }
}
