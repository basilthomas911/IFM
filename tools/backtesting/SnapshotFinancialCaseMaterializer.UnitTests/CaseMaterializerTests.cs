using System.Collections.Immutable;
using System.Text.Json;
using Ifm.SnapshotFinancialOwnedComposition;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
public sealed class CaseMaterializerTests
{
 static ImmutableArray<EsDailyStrategySnapshot> Inputs(){var root=new DirectoryInfo(AppContext.BaseDirectory);while(root is not null&&!Directory.Exists(Path.Combine(root.FullName,"tools/backtesting/fixtures")))root=root.Parent;using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root!.FullName,"tools/backtesting/fixtures/es-daily-snapshot/v1/morning-bull-profit.opening-group.json")));return JsonSerializer.Deserialize<ImmutableArray<EsDailyStrategySnapshot>>(doc.RootElement.GetProperty("snapshots"),EsDailySnapshotJson.CreateOptions());}
 static FinancialOwnedSubject Subject()=>new(Guid.NewGuid(),1,Guid.NewGuid(),Guid.NewGuid(),"declared-source","1","1","paper","ES20261218");
 static EsDailyAuthorizedSnapshotProjection Projection(ImmutableArray<EsDailyStrategySnapshot> input)=>new("ES20261218",new(2026,11,4),new('a',64),1793802779000000000,input[0].Configuration,null,"ControlledComponentFixture",WorkflowTargets:input.ToImmutableDictionary(x=>x.Identity.StrategyCode,x=>new EsDailySnapshotAuxiliaryTarget{Configuration=x.Configuration with{Value=x.Configuration.Value! with{BundleId=EsDailyField<string>.Present(Guid.NewGuid().ToString("D")),ContentSha256=EsDailyField<string>.Present(new('b',64))}},Catalog=x.Catalog with{Value=x.Catalog.Value! with{DeploymentId=EsDailyField<string>.Present(Guid.NewGuid().ToString("D")),CapabilitySha256=EsDailyField<string>.Present(new('c',64))}}}));
 static EsDailyCanonicalLimits Limits()=>new(128,2097152,10000);
 [Theory][InlineData(0,0)][InlineData(1,99)][InlineData(99,1)]
 public void Publication_cut_maps_only_the_same_instant_to_the_existing_utc_ceil(int fraction,int delta)
 {const long aligned=1793802780000001000;var original=aligned+fraction;Assert.Equal(original+delta,FinancialCaseMaterializer.LogicalPublicationCutNs(original));}
 [Fact]public void Actual_expired_publication_bound_is_captured_for_the_operators_instead_of_retaining_authored_validity()
 {
  var input=Inputs();var projection=Projection(input);var key=input[0].Identity.StrategyCode;var target=projection.WorkflowTargets![key];var config=target.Configuration!;const string expired="1793802779000000000";
  projection=projection with{WorkflowTargets=projection.WorkflowTargets.SetItem(key,target with{Configuration=config with{Value=config.Value! with{EffectiveEndNs=config.Value!.EffectiveEndNs with{Value=config.Value.EffectiveEndNs.Value! with{ExactText=expired}}}}})};
  var output=FinancialCaseMaterializer.RebindInputs(Subject(),input,projection,Limits());Assert.Equal(expired,output.Single(s=>s.Identity.StrategyCode==key).Configuration.Value!.EffectiveEndNs.Value!.ExactText);
 }
 [Fact]public void Runtime_reference_rebinding_preserves_authored_decision_values_and_receipts()
 {
  var input=Inputs();var subject=Subject();var actual=Projection(input);var output=FinancialCaseMaterializer.RebindInputs(subject,input,actual,Limits());
  Assert.Equal(4,output.Length);foreach(var pair in input.Zip(output)){Assert.NotEqual(pair.First.Identity.EvaluationId,pair.Second.Identity.EvaluationId);Assert.Equal(subject.RunId.ToString("D"),pair.Second.Identity.EvaluationScopeId);Assert.Equal(pair.First.Configuration.Value!.PublicationReceipt,pair.Second.Configuration.Value!.PublicationReceipt);Assert.Equal(actual.WorkflowTargets![pair.Second.Identity.StrategyCode].Configuration!.Value!.BundleId.Value,pair.Second.Configuration.Value.BundleId.Value);Assert.Equal(pair.First.Catalog.Value!.CapabilitySha256.Status,pair.Second.Catalog.Value!.CapabilitySha256.Status);FinancialMaterializedNumericRules.RequireDecisionNumbersUnchanged(pair.First,pair.Second);}
  var second=FinancialCaseMaterializer.RebindInputs(subject,input,actual,Limits());Assert.Equal(output.Select(x=>x.Identity.EvaluationId),second.Select(x=>x.Identity.EvaluationId));var fresh=FinancialCaseMaterializer.RebindInputs(Subject(),input,actual,Limits());Assert.Empty(output.Select(x=>x.Identity.EvaluationId).Intersect(fresh.Select(x=>x.Identity.EvaluationId)));
 }
 [Theory][InlineData("enabled")][InlineData("number")][InlineData("unavailable")][InlineData("missing-target")][InlineData("contract")]
 public void Actual_business_mismatch_is_reported_instead_of_fitting_the_case(string fault)
 {
  var input=Inputs();var actual=Projection(input);var key=input[0].Identity.StrategyCode;var target=actual.WorkflowTargets![key];var configuration=target.Configuration!;
  if(fault=="enabled")configuration=configuration with{Value=configuration.Value! with{Enabled=EsDailyField<EsDailyFlag>.Present(new(false))}};
  if(fault=="number")configuration=configuration with{Value=configuration.Value! with{RequiredCapitalPerContract=EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Decimal,"USD","Controlled",ExactText:"999"))}};
  if(fault=="unavailable")configuration=EsDailyField<EsDailyResolvedConfiguration>.Missing("Declared missing");
  actual=actual with{WorkflowTargets=actual.WorkflowTargets.SetItem(key,target with{Configuration=configuration})};if(fault=="missing-target")actual=actual with{WorkflowTargets=actual.WorkflowTargets.Remove(key)};if(fault=="contract")actual=actual with{Contract="ES20270319"};
  Assert.Throws<InvalidDataException>(()=>FinancialCaseMaterializer.RebindInputs(Subject(),input,actual,Limits()));
 }
}
