using System.Text;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

public sealed class SnapshotFinancialEnvelopeLimitTests
{
 [Theory]
 [InlineData(1_048_576,true)]
 [InlineData(1_048_577,true)]
 [InlineData(2_097_152,true)]
 [InlineData(2_097_153,false)]
 public void SnapshotEvidenceHasASeparateBoundedTotalEnvelope(int bytes,bool accepted)
 {
  var input=new byte[bytes];Encoding.ASCII.GetBytes("IFM.ESDAILY.SNAPSHOT.RISK.v1\n").CopyTo(input,0);
  Assert.Equal(accepted,EsDailySubmissionInputLimits.IsWithinBound(input));
  if(!accepted)Assert.Throws<InvalidDataException>(()=>EsDailySnapshotRiskInputCodec.Decode(input));
 }
 [Theory]
 [InlineData(1_048_576,true)]
 [InlineData(1_048_577,false)]
 public void LegacyInputsKeepTheirOriginalOneMiBBound(int bytes,bool accepted)
  =>Assert.Equal(accepted,EsDailySubmissionInputLimits.IsWithinBound(new byte[bytes]));
 [Fact]public void MissingInputAndOversizedUnrecognizedPrefixesAreNotSnapshotEvidence()
 {
  Assert.False(EsDailySubmissionInputLimits.IsWithinBound(null));
  var input=new byte[1_048_577];Encoding.ASCII.GetBytes("IFM.ESDAILY.SNAPSHOT.RISK.v2\n").CopyTo(input,0);
  Assert.False(EsDailySubmissionInputLimits.IsWithinBound(input));
  Assert.Equal(1_048_576,EsDailySnapshotRiskInputCodec.Limits.MaxBytes);
  Assert.Equal(128,EsDailySnapshotRiskInputCodec.Limits.MaxDepth);
 }
}
