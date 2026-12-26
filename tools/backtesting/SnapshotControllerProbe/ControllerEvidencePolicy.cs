using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotControllerProbe;
public sealed record ControllerEvidencePolicy(string Schema,string AdministrativeResourcesSha256,int MaxRowsPerTable,int MaxTotalRows,long MaxObservationPayloadBytes,int ObservationTimeoutSeconds,int MaxTables,int MaxDiagnostics,long MaximumOriginalBytes,long MaximumOriginalAggregateBytes,long BaseMemoryReserveBytes,long ArchiveRetentionReserveBytes)
{
 public static ControllerEvidencePolicy Load(WorkerPinnedFile? pin,SupervisionProfile resources)
 {
  if(pin is null)throw new InvalidDataException("SNAPSHOT.CONTROLLER.EVIDENCE_POLICY_REQUIRED");
  WorkerV2Files.Verify(pin);var value=WorkerV2Files.ReadJson<ControllerEvidencePolicy>(pin.Path,65536);value.Validate(resources);return value;
 }
 public void Validate(SupervisionProfile resources)
 {
  if(Schema!="IFM.ControllerEvidencePolicy.v1"||AdministrativeResourcesSha256!=resources.Sha256)throw new InvalidDataException("SNAPSHOT.CONTROLLER.EVIDENCE_POLICY_IDENTITY");
  if(MaxRowsPerTable is <1 or >100000||MaxTotalRows<MaxRowsPerTable||MaxTotalRows>1000000||MaxObservationPayloadBytes is <1 or >268435456||ObservationTimeoutSeconds<1||ObservationTimeoutSeconds>resources.IoSeconds||ObservationTimeoutSeconds>resources.PhaseSeconds||MaxTables is <1 or >128||MaxDiagnostics is <1 or >1024||MaximumOriginalBytes<MaxObservationPayloadBytes||MaximumOriginalBytes>268435456||MaximumOriginalAggregateBytes<MaximumOriginalBytes||BaseMemoryReserveBytes<1073741824||ArchiveRetentionReserveBytes<MaximumOriginalAggregateBytes)
   throw new InvalidDataException("SNAPSHOT.CONTROLLER.EVIDENCE_POLICY_LIMITS");
  if(checked(12*MaxObservationPayloadBytes+3*MaximumOriginalBytes+BaseMemoryReserveBytes)>resources.ProcessMemoryBytes||checked(MaximumOriginalAggregateBytes+ArchiveRetentionReserveBytes)>resources.OriginalRetentionBytes)throw new InvalidDataException("SNAPSHOT.CONTROLLER.EVIDENCE_POLICY_RESOURCE_RESERVE");
 }
 public PrivateSnapshotObservationLimits ObservationBounds=>new(MaxRowsPerTable,MaxTotalRows,MaxObservationPayloadBytes,TimeSpan.FromSeconds(ObservationTimeoutSeconds),MaxTables,MaxDiagnostics);
}
internal sealed class ControllerOriginalBudget(long maximum)
{
 public long Bytes{get;private set;}
 public void Reserve(long bytes){if(bytes<0||bytes>maximum-Bytes)throw new InvalidDataException("SNAPSHOT.CONTROLLER.ORIGINAL_AGGREGATE_BYTES");Bytes+=bytes;}
}
internal sealed class ControllerBoundedJsonStream(long maximum):MemoryStream
{
 void Check(int count){if(count<0||Position>maximum-count)throw new InvalidDataException("SNAPSHOT.CONTROLLER.ORIGINAL_BYTES");}
 public override void Write(byte[] buffer,int offset,int count){Check(count);base.Write(buffer,offset,count);}
 public override void Write(ReadOnlySpan<byte> buffer){Check(buffer.Length);base.Write(buffer);}
 public override void WriteByte(byte value){Check(1);base.WriteByte(value);}
}
