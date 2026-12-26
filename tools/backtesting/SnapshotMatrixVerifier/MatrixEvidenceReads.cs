using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotMatrixVerifier;
public enum MatrixEvidenceRole { Evidence,Case,Prepared,EffectAudit }
public sealed record MatrixEvidencePin(MatrixEvidenceRole Role,WorkerPinnedFile Pin);
public static class MatrixEvidenceReads
{
 public const long EvidenceLimit=128L*1024*1024,AggregateLimit=256L*1024*1024,CaseLimit=32L*1024*1024,PreparedLimit=1024*1024,EffectLimit=65536;
 public static long Limit(MatrixEvidenceRole role)=>role switch{MatrixEvidenceRole.Case=>CaseLimit,MatrixEvidenceRole.Prepared=>PreparedLimit,MatrixEvidenceRole.EffectAudit=>EffectLimit,MatrixEvidenceRole.Evidence=>EvidenceLimit,_=>throw new InvalidDataException("MATRIX.EVIDENCE.UNKNOWN_ROLE")};
 public static void ValidateAll(IEnumerable<MatrixEvidencePin> selected)
 {
  long total=0;var count=0;foreach(var entry in selected){if(++count>144||entry.Pin.Bytes<1||entry.Pin.Bytes>Limit(entry.Role)||entry.Pin.Sha256.Length!=64||!entry.Pin.Sha256.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("MATRIX.EVIDENCE.PIN_LIMIT");if(entry.Pin.Bytes>AggregateLimit-total)throw new InvalidDataException("MATRIX.EVIDENCE.AGGREGATE_LIMIT");total+=entry.Pin.Bytes;}
 }
 public static byte[] Read(WorkerPinnedFile pin,MatrixEvidenceRole role=MatrixEvidenceRole.Evidence)
 {
  ValidateAll([new(role,pin)]);var bytes=WorkerV2Files.Read(pin.Path,Limit(role));if(bytes.LongLength!=pin.Bytes||WorkerV2Files.Hash(bytes)!=pin.Sha256)throw new InvalidDataException("MATRIX.EVIDENCE.ACTUAL_PIN_MISMATCH");return bytes;
 }
}
