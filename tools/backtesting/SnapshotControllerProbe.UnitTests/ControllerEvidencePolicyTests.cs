using Ifm.SnapshotControllerProbe;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace Ifm.SnapshotControllerProbe.UnitTests;
public sealed class ControllerEvidencePolicyTests
{
 const long MiB=1024*1024;static readonly string Sha=new('a',64);
 static SupervisionProfile Resources()=>new(Sha,"owned",600,60,100,300,120,180,30,15,10000,64*MiB,64,4096*MiB,64,10240*MiB,5120*MiB,2048*MiB,1024*MiB,500,4*MiB,100,new(1,1,100,1000,1,1,100,100,100,100));
 static ControllerEvidencePolicy Policy()=>new("IFM.ControllerEvidencePolicy.v1",Sha,4096,16384,128*MiB,30,64,128,256*MiB,1024*MiB,1024*MiB,2048*MiB);
 [Fact]public void ExplicitStatefulPolicyAccommodatesActualSixCopyLowerBoundAboveOldLimit()
 {
  var p=Policy();p.Validate(Resources());long actualDtoBytes=2975882;Assert.True(actualDtoBytes*6>16*MiB);Assert.True(actualDtoBytes*6<p.MaxObservationPayloadBytes);
  var bytes=ControllerEvidenceGuards.SerializeOriginal("StrategyAuditSource",new{Payload=new string('x',18*1024*1024)},p.MaximumOriginalBytes);Assert.True(bytes.Length>16*MiB);
 }
 [Fact]public void SerializationStopsAtDeclaredCapAndAggregateCannotExceedCap()
 {
  Assert.Throws<InvalidDataException>(()=>ControllerEvidenceGuards.SerializeOriginal("StrategyAuditSource",new{Payload=new string('x',2*1024*1024)},MiB));
  var b=new ControllerOriginalBudget(10);b.Reserve(6);Assert.Throws<InvalidDataException>(()=>b.Reserve(5));Assert.Equal(6,b.Bytes);b.Reserve(4);Assert.Equal(10,b.Bytes);
 }
 [Fact]public void PolicyRequiresExactResourceIdentityAndPhysicalReserves()
 {
  Assert.Throws<InvalidDataException>(()=>(Policy() with{AdministrativeResourcesSha256=new('b',64)}).Validate(Resources()));
  Assert.Throws<InvalidDataException>(()=>Policy().Validate(Resources() with{ProcessMemoryBytes=2048*MiB}));
  Assert.Throws<InvalidDataException>(()=>Policy().Validate(Resources() with{OriginalRetentionBytes=2048*MiB}));
  Assert.Throws<InvalidDataException>(()=>ControllerEvidencePolicy.Load(null,Resources()));
  Assert.Throws<InvalidDataException>(()=>(Policy() with{Schema="unknown"}).Validate(Resources()));
 }
 [Fact]public void EffectProofRetainsItsSmallerContractLimit()=>Assert.Throws<InvalidDataException>(()=>ControllerEvidenceGuards.SerializeOriginal("EffectAudit",new{Payload=new string('x',65536)},256*MiB));
}
