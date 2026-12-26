using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;
namespace Ifm.ResearchCausalSnapshots;
public sealed record ResearchHistoryRecipe(int Version,string CorpusId,DateOnly ValueDate,string Contract,long BeforeCurrentSourceNs,long ModeledAvailableNs,ResearchPinnedInput PreparedFeatures,DateOnly[] GuardSessions,DateOnly[] H2Sessions,string CompletionModel="PinnedPriorFeatureRecord.NotEventStoreReceipt.v1");
public sealed record ResearchHistoryTarget(EsDailyStrategyCode Target,EsDailyGuardCutoffs? Guard,EsDailyFailureContext? H2);
public sealed record ResearchHistoryProjection(string Contract,string Classification,string FixtureSha256,int PriorSessions,int RecalculatedRawSessions,long MaximumPriorSourceNs,long ModeledAvailableNs,EsDailyHistorySession[] SourceSessions,DateOnly[] GuardRoster,DateOnly[] H2Roster,ImmutableArray<ResearchHistoryTarget> Targets);
/// <summary>Pure preserved-feature projection through the same C# guard/H2 calculations. No import, readiness, event IDs, financial account or actor.</summary>
public static class ResearchPureHistoryProjection
{
 public static ResearchHistoryProjection Create(ResearchHistoryRecipe recipe)
 {
  if(recipe.Version!=1||string.IsNullOrWhiteSpace(recipe.CorpusId)||recipe.ValueDate.Year<1971||recipe.Contract is not{Length:10}||!recipe.Contract.StartsWith("ES",StringComparison.Ordinal)||recipe.BeforeCurrentSourceNs<=0||recipe.ModeledAvailableNs<=0||recipe.ModeledAvailableNs>recipe.BeforeCurrentSourceNs||recipe.CompletionModel!="PinnedPriorFeatureRecord.NotEventStoreReceipt.v1"||recipe.GuardSessions.Length==0||recipe.H2Sessions.Length>5||recipe.GuardSessions.Any(d=>d>=recipe.ValueDate)||recipe.H2Sessions.Any(d=>d>=recipe.ValueDate)||!recipe.GuardSessions.SequenceEqual(recipe.GuardSessions.Distinct().Order())||!recipe.H2Sessions.SequenceEqual(recipe.H2Sessions.Distinct().Order()))throw new InvalidDataException("RESEARCH.HISTORY.EXPLICIT_CAUSAL_RECIPE_REQUIRED");
  using var fixture=JsonDocument.Parse(ResearchCorpusScope.ReadPinned(recipe.PreparedFeatures,33_554_432));var entries=fixture.RootElement.GetProperty("Entries");
  var results=entries.EnumerateArray().Select(e=>e.GetProperty("Result").Deserialize<EsDailyArchiveImportResult>()??throw new InvalidDataException("RESEARCH.HISTORY.FEATURE_RESULT_REQUIRED")).Where(r=>r.Summary.Date<recipe.ValueDate).ToArray();
  var sessions=results.Select(r=>r.Summary).OrderBy(s=>s.Date).ToArray();if(sessions.Length==0||sessions.Select(s=>s.Date).Distinct().Count()!=sessions.Length||sessions.Any(s=>s.CompletedThroughNs<=0||s.CompletedThroughNs>=recipe.BeforeCurrentSourceNs||s.SourceOrdinal<=0||s.SourceLineage!="RawWithInitialBarCalibration.v1"||s.SourceResolution!="RawTrades.v1")||results.Any(r=>r.Provenance.OriginalRows<=0||r.Provenance.WarmupBars<=0))throw new InvalidDataException("RESEARCH.HISTORY.ORIGINAL_PRIOR_SOURCE_CUT_REQUIRED");
  var required=recipe.GuardSessions.Concat(recipe.H2Sessions).Distinct().ToArray();if(required.Any(d=>sessions.All(s=>s.Date!=d)))throw new InvalidDataException("RESEARCH.HISTORY.EXPECTED_PRIOR_SESSION_MISSING");
  var scopeId=new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(recipe.CorpusId+"/"+recipe.PreparedFeatures.Sha256)).AsSpan(0,16));var state=new EsDailyHistoryDefinition(new(scopeId,"RawWithInitialBarCalibration.v1"),0,sessions,[]);var month=new DateOnly(recipe.ValueDate.Year,recipe.ValueDate.Month,1);var guard=EsDailyHistoryCalculations.Guard(state,month,recipe.GuardSessions);var targets=ImmutableArray.CreateBuilder<ResearchHistoryTarget>();
  foreach(var code in Enum.GetValues<EsDailyStrategyCode>()){if(code==EsDailyStrategyCode.MorningBear){targets.Add(new(code,null,null));continue;}var bear=code==EsDailyStrategyCode.AfternoonBearExtension;var h=EsDailyHistoryCalculations.FailureContext(state,recipe.ValueDate,recipe.H2Sessions,bear?EsDailyHistoryClock.Bear:EsDailyHistoryClock.Bull,bear?-1:1);targets.Add(new(code,code==EsDailyStrategyCode.MorningBull?guard:null,h));}
  return new(recipe.Contract,"ResearchCausalProjectionWithDeclaredCompletionAvailabilityModel",recipe.PreparedFeatures.Sha256,sessions.Length,0,sessions.Max(s=>s.CompletedThroughNs),recipe.ModeledAvailableNs,sessions,recipe.GuardSessions.ToArray(),recipe.H2Sessions.ToArray(),targets.ToImmutable());
 }
}
