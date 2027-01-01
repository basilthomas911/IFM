using System.Collections.Immutable;
using Microsoft.Extensions.Configuration;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Explicit candidate artifact binding. Packaging a recipe never enables it or publishes a Development parameter row.</summary>
public static class EsDailyCandidateFundingBinding
{
 public static async Task<EsDailyBoundFundingRecipe?> ReadAsync(IConfiguration configuration,EsDailyCanonicalLimits limits,CancellationToken token)
 {
  const string prefix="AppSettings:EsDailySnapshot:FundingRecipe:";
  var path=configuration[prefix+"Path"];var expectedHash=configuration[prefix+"FileSha256"];var reference=configuration[prefix+"PublicationReference"];
  if(string.IsNullOrEmpty(path)||string.IsNullOrEmpty(expectedHash)||string.IsNullOrEmpty(reference))return null;
  var actual=Path.IsPathRooted(path)?Path.GetFullPath(path):Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,path));
  if(new FileInfo(actual).Length>limits.MaxBytes)throw new InvalidDataException("Candidate funding recipe exceeds its configured byte bound.");
  return EsDailyFundingRecipeContract.Bind(await File.ReadAllBytesAsync(actual,token).ConfigureAwait(false),expectedHash,reference,limits);
 }
 public static EsDailyResolvedConfiguration Apply(EsDailyResolvedConfiguration configuration,EsDailyBoundFundingRecipe? funding)
 {
  if(funding is null)return configuration with{FundingPolicy=EsDailyField<string>.Missing("Explicit candidate funding recipe path, file hash and publication reference are required."),RequiredCapitalPerContract=EsDailyField<EsDailyNumber>.Missing("Required capital is not inferred from the live margin policy.")};
  var values=configuration.FundingSettings.Value?.Items??ImmutableArray<EsDailyPolicyScalar>.Empty;
  var recipe=funding.Recipe;
  values=values.Add(new("MinimumMarginPerContract",EsDailyField<EsDailyNumber>.Present(recipe.MinimumMarginPerContract,funding.Receipt)))
   .Add(new("RequiredCapitalPerContract",EsDailyField<EsDailyNumber>.Present(recipe.RequiredCapitalPerContract,funding.Receipt)));
  return configuration with{
   FundingPolicy=EsDailyField<string>.Present(recipe.RecipeId,funding.Receipt),
   MinimumMarginPerContract=EsDailyField<EsDailyNumber>.Present(recipe.MinimumMarginPerContract,funding.Receipt),
   RequiredCapitalPerContract=EsDailyField<EsDailyNumber>.Present(recipe.RequiredCapitalPerContract,funding.Receipt),
   FundingSettings=EsDailyField<EsDailyPolicyScalars>.Present(new(){Items=values},funding.Receipt)
  };
 }
}
