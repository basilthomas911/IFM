using System.Security.Cryptography;
using System.Text.Json;
using Ifm.ResearchCausalSnapshots;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class ResearchCaseBindingTests
{
 static string Root=>Environment.GetEnvironmentVariable("SP15_CAUSAL_SNAPSHOT_ROOT")!;
 [Fact]public void First_chronological_group_binds_actual_frozen_research_profile_and_shared_command_codec_without_running_strategy()
 {
  var json=EsDailySnapshotJson.CreateOptions();var value=JsonSerializer.Deserialize<EsDailySnapshotCase>(File.ReadAllBytes(Path.Combine(Root,"case-first-group.json")),json)!;var effect=JsonSerializer.Deserialize<EsDailyEffectPolicy>(File.ReadAllBytes(Path.Combine(Root,"effect-policy.json")),json)!;var path=Environment.GetEnvironmentVariable("SP15_RESEARCH_PROFILE")??throw new InvalidOperationException("Explicit frozen profile required");var bytes=File.ReadAllBytes(path);var limits=new EsDailyCanonicalLimits(128,1048576,100000);var binding=SnapshotRuntimeProfiles.Resolve(new WorkerPinnedFile(Path.GetFullPath(path),bytes.Length,Convert.ToHexStringLower(SHA256.HashData(bytes))),value.Profile,effect,limits);SnapshotRuntimeProfiles.RequireRuntimeReadiness(binding);Assert.False(binding.Capability.AllowFinancialCommit);Assert.False(binding.Manifest.Recipe.RequiresNats);Assert.False(binding.Manifest.Recipe.RequiresNativeMarketData);
  var group=SnapshotHistoricalGroupBinding.Resolve(value,binding,Assert.Single(value.Scenario),reference=>File.ReadAllBytes(Path.Combine(Root,reference.Locator!)),limits);Assert.Equal(4,group.Snapshots.Length);Assert.False(group.ObservedMarketAndFinancialParityQualified);foreach(var snapshot in group.Snapshots){var encoded=SnapshotSuppliedCommandEncoding.Encode(snapshot,value.Clock,value.Scenario[0].ItemId,limits);Assert.NotNull(encoded);}
  Assert.Empty(value.Assertions);Assert.Equal(4,value.Snapshots.Length);Assert.Equal("historical-0001",value.Scenario[0].ItemId);Assert.Equal(value.ContentHash,EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(value with{ContentHash=""},json),true),new(128,33554432,100000)));
 }
 [Fact]public void Research_case_author_rejects_financial_effect_capability_before_case_creation()
 {
  var json=EsDailySnapshotJson.CreateOptions();var effect=JsonSerializer.Deserialize<EsDailyEffectPolicy>(File.ReadAllBytes(Path.Combine(Root,"effect-policy.json")),json)!;Assert.Throws<InvalidDataException>(()=>ResearchCaseAuthoring.FirstSourceGroup(null!,[],[],effect with{AllowedEffects=effect.AllowedEffects.Add("CashMutation")}));
 }
 [Fact]public void Evaluation_projection_does_not_round_a_snapshot_cut_into_the_future_or_change_original_nanoseconds(){const long original=1793716200118519248;var projected=HistoricalEvaluationClockProjection.CeilToUtcTick(original);Assert.Equal(1793716200118519300,projected);Assert.Equal(0,projected%100);Assert.InRange(projected-original,0,99);Assert.Equal(projected,HistoricalEvaluationClockProjection.CeilToUtcTick(projected));Assert.Throws<OverflowException>(()=>HistoricalEvaluationClockProjection.CeilToUtcTick(long.MaxValue));Assert.Throws<ArgumentOutOfRangeException>(()=>HistoricalEvaluationClockProjection.CeilToUtcTick(0));}
}
