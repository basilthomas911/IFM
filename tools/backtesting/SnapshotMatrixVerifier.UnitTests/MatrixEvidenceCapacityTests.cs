using Ifm.SnapshotMatrixVerifier;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotMatrixVerifier.UnitTests;
public sealed class MatrixEvidenceCapacityTests
{
 static MatrixEvidencePin Pin(long bytes,MatrixEvidenceRole role=MatrixEvidenceRole.Evidence)=>new(role,new("C:/controlled-not-read/evidence.json",bytes,new string('a',64)));
 [Theory][InlineData(33554433L)][InlineData(100663296L)][InlineData(134217728L)]
 public void LegitimateEvidenceMetadataAboveOld32MiBCapIsAdmittedBeforeRead(long bytes)=>MatrixEvidenceReads.ValidateAll([Pin(bytes)]);
 [Fact] public void ExactAggregate256MiBIsAdmitted()=>MatrixEvidenceReads.ValidateAll([Pin(134217728),Pin(134217728)]);
 [Fact] public void AggregateOneByteOver256MiBRejectsBeforeFileAccess()=>Assert.Throws<InvalidDataException>(()=>MatrixEvidenceReads.ValidateAll([Pin(134217728),Pin(134217728),Pin(1)]));
 [Fact] public void EvidenceOneByteAbove128MiBRejectsBeforeRead()=>Assert.Throws<InvalidDataException>(()=>MatrixEvidenceReads.ValidateAll([Pin(134217729)]));
 [Theory][InlineData(MatrixEvidenceRole.Case,33554432L)][InlineData(MatrixEvidenceRole.Prepared,1048576L)][InlineData(MatrixEvidenceRole.EffectAudit,65536L)]
 public void ExactStricterRoleCapsRemainAndNextByteRejects(MatrixEvidenceRole role,long maximum){MatrixEvidenceReads.ValidateAll([Pin(maximum,role)]);Assert.Throws<InvalidDataException>(()=>MatrixEvidenceReads.ValidateAll([Pin(maximum+1,role)]));}
 [Theory][InlineData(0L)][InlineData(-1L)][InlineData(long.MaxValue)]
 public void ImpossibleMetadataNeverReachesRead(long bytes)=>Assert.Throws<InvalidDataException>(()=>MatrixEvidenceReads.ValidateAll([Pin(bytes)]));
 [Fact] public void ActualBytesAreVerifiedExactlyNeverCroppedToDeclaredLength()
 {
  var path=Path.Combine(Path.GetTempPath(),"matrix-evidence-"+Guid.NewGuid().ToString("N")+".json");var bytes="{\"actual\":true}"u8.ToArray();File.WriteAllBytes(path,bytes);var pin=new WorkerPinnedFile(path,bytes.Length,WorkerV2Files.Hash(bytes));Assert.Equal(bytes,MatrixEvidenceReads.Read(pin));Assert.Throws<InvalidDataException>(()=>MatrixEvidenceReads.Read(pin with{Bytes=1}));Assert.Throws<InvalidDataException>(()=>MatrixEvidenceReads.Read(pin with{Sha256=new string('f',64)}));
 }
}
