using System.Collections.Immutable;
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class Sp04CandidateFundingBindingTests
{
 static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
 [Fact] public async Task MissingExplicitBindingNeverLoadsAPackagedRecipeByDefault()
 {
  Assert.Null(await EsDailyCandidateFundingBinding.ReadAsync(new ConfigurationBuilder().Build(),Limits,default));
  var original=new EsDailyResolvedConfiguration{MinimumMarginPerContract=Number("30000"),FundingSettings=EsDailyField<EsDailyPolicyScalars>.Present(new(){Items=[new("MarginPerGrossContract",Number("30000"))]})};
  var missing=EsDailyCandidateFundingBinding.Apply(original,null);
  Assert.Null(missing.RequiredCapitalPerContract.Value);Assert.Null(missing.FundingPolicy.Value);Assert.Equal("30000",original.MinimumMarginPerContract.Value!.ExactText);
  Assert.Equal("30000",missing.FundingSettings.Value!.Items.Single().Value.Value!.ExactText);
 }
 [Fact] public async Task ExplicitArtifactReferenceSuppliesDataWithoutChangingActualMarginOrTradingAuthority()
 {
  var path=Path.Combine(AppContext.BaseDirectory,"backtesting/recipes/es-daily/funding/v1/minimum25000-required50000.candidate.json");
  Assert.True(File.Exists(path),"The actual Core package must include its candidate data artifact.");
  var hash=Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(path)));
  var values=new Dictionary<string,string?>{{"AppSettings:EsDailySnapshot:FundingRecipe:Path",path},{"AppSettings:EsDailySnapshot:FundingRecipe:FileSha256",hash},{"AppSettings:EsDailySnapshot:FundingRecipe:PublicationReference","IsolatedCandidate/ES.Daily.Funding.Minimum25000.Capital50000/v1"}};
  var bound=await EsDailyCandidateFundingBinding.ReadAsync(new ConfigurationBuilder().AddInMemoryCollection(values).Build(),Limits,default);
  Assert.NotNull(bound);Assert.False(bound.Recipe.SuppliesTradingAuthority);
  var original=new EsDailyResolvedConfiguration{FundingSettings=EsDailyField<EsDailyPolicyScalars>.Present(new(){Items=[new("MarginPerGrossContract",Number("30000"))]})};
  var captured=EsDailyCandidateFundingBinding.Apply(original,bound);
  Assert.Equal("50000",captured.RequiredCapitalPerContract.Value!.ExactText);Assert.Equal("25000",captured.MinimumMarginPerContract.Value!.ExactText);
  Assert.Equal("30000",captured.FundingSettings.Value!.Items.Single(v=>v.Name=="MarginPerGrossContract").Value.Value!.ExactText);
  values.Remove("AppSettings:EsDailySnapshot:FundingRecipe:PublicationReference");
  Assert.Null(await EsDailyCandidateFundingBinding.ReadAsync(new ConfigurationBuilder().AddInMemoryCollection(values).Build(),Limits,default));
 }
 static EsDailyField<EsDailyNumber> Number(string value)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Decimal,"USD/contract","test",ExactText:value));
}
