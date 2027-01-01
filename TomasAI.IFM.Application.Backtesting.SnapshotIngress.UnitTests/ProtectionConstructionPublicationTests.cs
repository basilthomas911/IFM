using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using static SnapshotAdapterFixture;
public sealed class ProtectionConstructionPublicationTests
{
 static EsDailyStrategySnapshot WithoutDerived(EsDailyStrategySnapshot s)=>s.Identity.StrategyCode switch{
  EsDailyStrategyCode.MorningBull=>s with{MorningBull=P(s.MorningBull.Value! with{Protection=new()})},
  EsDailyStrategyCode.MorningBear=>s with{MorningBear=P(s.MorningBear.Value! with{Protection=new()})},
  EsDailyStrategyCode.AfternoonBullFade=>s with{AfternoonBullFade=P(s.AfternoonBullFade.Value! with{Protection=new()})},
  _=>s with{AfternoonBearExtension=P(s.AfternoonBearExtension.Value! with{Protection=new()})}};
 static EsDailyStrategySnapshot Published(EsDailyStrategyCode target,decimal? drawdown){var s=WithoutDerived(Input(target));var c=s.Configuration.Value!;return s with{Extensions=s.Extensions.SetItem(EsDailyProtectionConstructionRecipeCodec.ExtensionKey,EsDailySnapshotProtectionPublication.Create(target,c.PolicyId.Value!,c.ConstructionPolicy.Value!,new string('c',64),c.ContentSha256.Value!,drawdown,Limits))};}
 [Theory][InlineData(EsDailyStrategyCode.MorningBull,10)][InlineData(EsDailyStrategyCode.MorningBear,40)][InlineData(EsDailyStrategyCode.AfternoonBullFade,10)][InlineData(EsDailyStrategyCode.AfternoonBearExtension,15)]
 public void CodeOwnedSourceRecipeComposesWithoutInventedNativeTrailOrAcceptedReceipt(EsDailyStrategyCode target,int distance)
 {
  var s=Published(target,target==EsDailyStrategyCode.MorningBear?2000m:null);var recipe=EsDailyProtectionConstructionRecipeCodec.Read(s.Extensions[EsDailyProtectionConstructionRecipeCodec.ExtensionKey],Limits);Assert.False(recipe.SuppliesExecutionReadiness);Assert.Equal(typeof(EsDailySnapshotCompositionPolicy).Assembly.ManifestModule.ModuleVersionId,recipe.ImplementationMvid);
  var actual=new EsDailySnapshotCompositionPolicy().Assess(s,Selected(s));Assert.True(actual.Decision==EsDailyBusinessDecision.Composed,actual.Explanation);var candidate=EsDailyComposedCandidateCodec.Read(actual.Checks.Single(c=>c.RuleCode==EsDailyComposedCandidateCodec.CheckCode).Actual);Assert.Equal(distance,candidate.TrailDistance);Assert.Contains(actual.Checks,c=>c.RuleCode=="OC.PROTECTION_CONSTRUCTION_RECIPE");
 }
 [Fact]public void MissingPublishedBearDrawdownCannotBecomeDefault2000(){var s=Published(EsDailyStrategyCode.MorningBear,null);var result=new EsDailySnapshotCompositionPolicy().Assess(s,Selected(s));Assert.Equal(EsDailyBusinessDecision.ConfigurationUnavailable,result.Decision);Assert.Contains("PublishedMorningBearDrawdown",result.Explanation);}
 [Fact]public void SuppliedConflictingDerivedTrailIsRejected(){var s=Published(EsDailyStrategyCode.MorningBull,null);s=s with{MorningBull=P(s.MorningBull.Value! with{Protection=P(new EsDailyProtectionPolicy{TrailDistance=D(.25m)})})};Assert.Equal(EsDailyBusinessDecision.InputUnavailable,new EsDailySnapshotCompositionPolicy().Assess(s,Selected(s)).Decision);}
 [Theory][InlineData("schema")][InlineData("implementation")][InlineData("profile")][InlineData("executionPermission")]
 public void UnknownOrConflictingRecipeCannotAuthorizeConstruction(string change)
 {
  var s=Published(EsDailyStrategyCode.MorningBull,null);var recipe=EsDailyProtectionConstructionRecipeCodec.Read(s.Extensions[EsDailyProtectionConstructionRecipeCodec.ExtensionKey],Limits);recipe=change switch{"schema"=>recipe with{Schema="Unknown.v9"},"implementation"=>recipe with{ImplementationMvid=Guid.NewGuid()},"profile"=>recipe with{ProfileId="AnotherPublishedProfile"},_=>recipe with{SuppliesExecutionReadiness=true}};recipe=EsDailyProtectionConstructionRecipeCodec.Seal(recipe,Limits);s=s with{Extensions=s.Extensions.SetItem(EsDailyProtectionConstructionRecipeCodec.ExtensionKey,EsDailyProtectionConstructionRecipeCodec.Write(recipe))};Assert.Equal(EsDailyBusinessDecision.ConfigurationUnavailable,new EsDailySnapshotCompositionPolicy().Assess(s,Selected(s)).Decision);
 }
}
