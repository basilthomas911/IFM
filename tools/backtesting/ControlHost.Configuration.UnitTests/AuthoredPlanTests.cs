using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
public sealed class AuthoredPlanTests {
 const string Profile="fb5ed8118761abbdb0e887fe4bc78f5936581c7442b1321d1332970cd84a1620";
 static byte[] Bytes()=>File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"supervision-plan.json"));
 [Fact]public void Actual_authored_candidate_has_explicit_measured_estimates(){var p=AuthoredCaseSupervisionPlan.Read(Bytes(),Profile,5118536403);Assert.Equal(5119584979,p.DiskEstimate.StagingBytes);Assert.Equal(5118536403,p.DiskEstimate.OriginalBytes);Assert.Equal(10573665702,p.DiskEstimate.Total);Assert.True(p.DiskEstimate.Total<10737418240);}
 [Fact]public void Wrong_profile_rejected()=>Assert.Throws<SupervisionException>(()=>AuthoredCaseSupervisionPlan.Read(Bytes(),new string('a',64),0));
 [Fact]public void Actual_input_underestimate_rejected()=>Assert.Throws<SupervisionException>(()=>AuthoredCaseSupervisionPlan.Read(Bytes(),Profile,5119584980));
 [Theory][InlineData("stagingBytes")][InlineData("mutableBytes")][InlineData("originalBytes")][InlineData("temporaryBytes")][InlineData("indexAndCompressionScratchBytes")]
 public void Missing_authored_category_rejected(string key){var n=JsonNode.Parse(Bytes())!;n["diskEstimate"]!.AsObject().Remove(key);Assert.ThrowsAny<Exception>(()=>AuthoredCaseSupervisionPlan.Read(System.Text.Encoding.UTF8.GetBytes(n.ToJsonString()),Profile,0));}
 [Fact]public void Negative_original_rejected(){var n=JsonNode.Parse(Bytes())!;n["diskEstimate"]!["originalBytes"]=-1;Assert.Throws<SupervisionException>(()=>AuthoredCaseSupervisionPlan.Read(System.Text.Encoding.UTF8.GetBytes(n.ToJsonString()),Profile,0));}
}