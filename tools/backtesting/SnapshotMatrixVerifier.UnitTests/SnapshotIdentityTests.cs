using Ifm.SnapshotControllerProbe;
using Ifm.SnapshotMatrixVerifier;
using Ifm.SnapshotOpeningVerifier.UnitTests;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotMatrixVerifier.UnitTests;
public sealed class SnapshotIdentityTests
{
 [Theory][InlineData("Exact")][InlineData("RehashedReplacement")][InlineData("ForgedOriginalHash")]
 public void ActualContentMustMatchAuthoredSnapshotRegardlessOfDenormalizedHash(string change)
 {
  var s=OpeningVerifierTests.Snapshot(EsDailyStrategyCode.MorningBull);s=s with{SnapshotHash=EsDailySnapshotWire.Hash(s,new(128,1048576,100000))};var observed=s;
  if(change!="Exact"){observed=s with{Extensions=s.Extensions.Add("changed",new EsDailyCanonicalValue.String("different facts"))};if(change=="RehashedReplacement")observed=observed with{SnapshotHash=EsDailySnapshotWire.Hash(observed,new(128,1048576,100000))};}
  var row=new PrivateSnapshotEvaluationObservation(s.Identity.EvaluationId,s.SnapshotHash,s.SnapshotHash!,observed,[],null,true,0,false,null);var errors=new List<string>();MatrixVerifier.VerifySnapshot(s,row,(yes,code)=>{if(!yes)errors.Add(code);});if(change=="Exact")Assert.Empty(errors);else Assert.Contains("SNAPSHOT.CANONICAL_IDENTITY",errors);
 }
}
