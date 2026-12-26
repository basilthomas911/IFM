using System.Collections.Immutable;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Ifm.InMemoryCSharp;
using Ifm.ResearchNormalPreparation;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed partial class PreparedWaveTests
{
 const string Work=@"D:\IFM\Backtesting\InMemoryCSharp\20261224T204920Z";
 const string CaseRoot=@"D:\IFM\Backtesting\B3-Candidate-Components\morning-bull-exp050-profit-v1\final-case-v1";
 const string SourceRoot=@"C:\Users\basil\.codex\worktrees\ifm-snapshot-sp02\ifm";
 static readonly EsDailyCanonicalLimits Limits=new(128,1024*1024,100000);
 static PreparedContext<EsDailyStrategySnapshot> Context()
 {
  using var profile=new FrozenProfile(Path.Combine(Work,"IM00-frozen-profile.json"),Path.Combine(CaseRoot,"case.json"),false);
  return PreparedContextLoader.Load(profile.CasePin,profile.Input("complete-future-tape.json"),new Dictionary<string,InputPin>{{"Raw.DBN",profile.Input("source.dbn")},{"calibration.json",profile.Input("calibration.json")}},e=>e.Deserialize<EsDailyStrategySnapshot>(EsDailySnapshotJson.CreateOptions())!);
 }
 static byte[] Pinned(string path,string sha){var bytes=File.ReadAllBytes(path);Assert.Equal(sha,Convert.ToHexStringLower(SHA256.HashData(bytes)));return bytes;}
 static async Task<PreparedWave> Prepare()
 {
  var context=Context();var dataset=PreparedPublicationDataset.Load(new(Path.Combine(Work,"morning-bull-profit-publications-v2.json"),"32c91172024ded914ee91b8651f21d3e4df896abf99a4e5e5c8ea14eef90dc60",51695),context);
  var recipe=JsonSerializer.Deserialize<ResearchPreparationRecipe>(Pinned(Path.Combine(SourceRoot,".artifacts/sp15/normal-preparation-input-component-v1/data/nov4-application-recipe.json"),"f385b00d58699309c0ad5846aea6783d2613ade8efb99964356c230c4f3388fe"),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
  var bytes=Pinned(Path.Combine(SourceRoot,"tools/backtesting/recipes/es-daily/funding/v1/minimum25000-required50000.candidate.json"),"08eba585c5b453b79291b7381761d4a17fcbcce2eb3eb4db5fda7ffe793c12c7");using var doc=JsonDocument.Parse(bytes);
  var funding=EsDailyFundingRecipeContract.Bind(bytes,"08eba585c5b453b79291b7381761d4a17fcbcce2eb3eb4db5fda7ffe793c12c7",doc.RootElement.GetProperty("publicationReference").GetString()!,Limits);
  var first=DateTime.UnixEpoch.AddTicks(PreparedWave.Integer(context.OpeningSnapshots[0].ObservationCut.Value!.ExchangeEventNs)/100);
  var policy=await PreparedPolicyProjection.CreateFromRecipeAsync(context.OpeningSnapshots,recipe,funding,first.AddSeconds(-1),first.AddMinutes(10),Guid.NewGuid(),Limits);
  return new(context,dataset,policy.Bindings);
 }
}
