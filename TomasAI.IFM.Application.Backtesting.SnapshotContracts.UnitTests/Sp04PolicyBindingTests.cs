using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class Sp04PolicyBindingTests
{
 const long Bar=1_800_000_000_000_000_000;
 static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
 static byte[] Recipe()=>File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Fixtures/minimum25000-required50000.candidate.json"));
 static string Hash(byte[] value)=>Convert.ToHexStringLower(SHA256.HashData(value));
 static EsDailyBoundFundingRecipe Bind(byte[] bytes)=>EsDailyFundingRecipeContract.Bind(bytes,Hash(bytes),"IsolatedCandidate/ES.Daily.Funding.Minimum25000.Capital50000/v1",Limits);
 [Fact] public void TruthfulTimesBeforeBarEndAreAcceptedOnlyWithinPublishedClockSkew()
 {
  var published=Bar-300_000_000;var calculated=Bar-400_000_000;
  Assert.True(EsDailyCompletedCohortPolicy.Assess(Bar+250_000_000,Bar+500_000_000,Bar,published,Bar+100_000_000,2_000_000_000,calculated).Usable);
  Assert.Equal(Bar-300_000_000,published);Assert.Equal(Bar-400_000_000,calculated);
  Assert.False(EsDailyCompletedCohortPolicy.Assess(Bar,Bar,Bar,Bar-2_000_000_001,Bar,2_000_000_000).Usable);
  Assert.True(EsDailyCompletedCohortPolicy.Assess(Bar,Bar,Bar,Bar-2_000_000_000,Bar,2_000_000_000).Usable);
 }
 [Fact] public void CohortAllowanceIsBoundedAndActualFutureAvailabilityNeverPasses()
 {
  Assert.True(EsDailyCompletedCohortPolicy.Assess(Bar+999_999_999,Bar+1_000_000_000,Bar-EsDailyCompletedCohortPolicy.IntervalNs,Bar,Bar,2_000_000_000).Usable);
  Assert.False(EsDailyCompletedCohortPolicy.Assess(Bar+1_000_000_000,Bar+1_000_000_000,Bar-EsDailyCompletedCohortPolicy.IntervalNs,Bar,Bar,2_000_000_000).Usable);
  Assert.False(EsDailyCompletedCohortPolicy.Assess(Bar,Bar,Bar,Bar,Bar+1,2_000_000_000).Usable);
  Assert.False(EsDailyCompletedCohortPolicy.Assess(Bar,Bar,Bar,Bar,0,2_000_000_000).Usable);
 }
 [Fact] public void ComposerRoundingRequeriesTickAndFloorsSignedDebitTwice()
 {
  var requests=new List<decimal>();
  var result=EsDailyCompositionRoundingPolicy.FloorTwice(6002.49m,value=>{requests.Add(value);return requests.Count==1?.25m:.5m;});
  Assert.Equal(new[]{6002.49m,6002.25m},requests);Assert.Equal(6002m,result);
  Assert.Equal(-6002.25m,EsDailyCompositionRoundingPolicy.FloorTwice(-6002.13m,_=>.25m));
  Assert.Throws<ArgumentOutOfRangeException>(()=>EsDailyCompositionRoundingPolicy.FloorTwice(1,_=>0));
 }
 [Fact] public void CandidateFundingRetainsSpecifiedAmountsIdentityEffectivityAndNoTradingAuthority()
 {
  var bytes=Recipe();var bound=Bind(bytes);
  Assert.Equal("25000",bound.Recipe.MinimumMarginPerContract.ExactText);Assert.Equal("50000",bound.Recipe.RequiredCapitalPerContract.ExactText);
  Assert.Equal("Candidate",bound.Recipe.Status);Assert.False(bound.Recipe.SuppliesTradingAuthority);Assert.Equal(Hash(bytes),bound.SourceFileSha256);
  Assert.True(EsDailyFundingRecipeContract.IsEffective(bound,0));Assert.False(EsDailyFundingRecipeContract.IsEffective(bound,-1));
  Assert.Equal(64,bound.ContentSha256.Length);Assert.IsType<EsDailyCanonicalValue.Map>(EsDailyFundingRecipeContract.Metadata(bound));
 }
 [Fact] public void FileAndPublicationBindingsCannotBeSubstituted()
 {
  var bytes=Recipe();Assert.Throws<InvalidDataException>(()=>EsDailyFundingRecipeContract.Bind(bytes,new string('0',64),"wrong",Limits));
  Assert.Throws<InvalidDataException>(()=>EsDailyFundingRecipeContract.Bind(bytes,Hash(bytes),"different-publication",Limits));
 }
 [Theory][InlineData("status")][InlineData("suppliesTradingAuthority")][InlineData("schema")][InlineData("minimumMarginPerContract")]
 public void FundingRecipeCannotClaimPublishedAuthorityOrDifferentNumericPolicy(string field)
 {
  var node=JsonNode.Parse(Recipe())!;
  if(field=="status")node[field]="Published";
  else if(field=="suppliesTradingAuthority")node[field]=true;
  else if(field=="schema")node[field]!["major"]=2;
  else node[field]!["exactText"]="1";
  Assert.Throws<InvalidDataException>(()=>Bind(Encoding.UTF8.GetBytes(node.ToJsonString())));
 }
}
