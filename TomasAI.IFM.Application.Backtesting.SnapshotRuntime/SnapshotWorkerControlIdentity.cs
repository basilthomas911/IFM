using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
/// <summary>Snapshot wire ownership and controller epoch/final-cut capability are distinct contracts.</summary>
public static class SnapshotWorkerControlIdentity
{
 public const string SnapshotContract="CaseSnapshotWorker.v1";
 public const string EpochFenceProtocol="CaseWorkerEpochFence.v2";
 public static ControlledWorkerIdentity Create(SnapshotWorkerOwnership ownership)
 {
  if(ownership.Version!=1||ownership.Contract!=SnapshotContract)throw new InvalidDataException("SNAPSHOT.IDENTITY.UNKNOWN_WIRE_OWNERSHIP");
  return new(ownership.WorkerToken,ownership.Worker.ProcessId,new DateTimeOffset(ownership.Worker.ProcessStartedUtcTicks,TimeSpan.Zero),WorkerV2Files.Hash(JsonSerializer.SerializeToUtf8Bytes(ownership,WorkerV2Files.Json)),EpochFenceProtocol);
 }
}
