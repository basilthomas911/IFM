using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class MaterializedInputsTests
{
 static readonly string Case=Path.Combine(FindRepo(),".artifacts/sp10/provenance-rebound-sp11c-v1/20261220T050720383308Z/opening/case.json");
 static string FindRepo(){var p=new DirectoryInfo(AppContext.BaseDirectory);while(p!=null){if(Directory.Exists(Path.Combine(p.FullName,"tools/backtesting/SnapshotFinancialMaterializedCommon")))return p.FullName;p=p.Parent;}throw new Exception("Repo required");}
 static ImmutableArray<EsDailyStrategySnapshot> Original(){var b=File.ReadAllBytes(Case);Assert.Equal("437af1b8d6876c30d5f8e4d79bed8e084cd80c8dbeab65fa256d4bece33b980b",WorkerV2Files.Hash(b));using var d=JsonDocument.Parse(b);return JsonSerializer.Deserialize<ImmutableArray<EsDailyStrategySnapshot>>(d.RootElement.GetProperty("snapshots"),EsDailySnapshotJson.CreateOptions());}
 static EsDailyStrategySnapshot Change(EsDailyStrategySnapshot s,string path,JsonNode? value){var n=JsonSerializer.SerializeToNode(s,EsDailySnapshotJson.CreateOptions())!;var parts=path.Split('/').Skip(1).ToArray();var parent=n;foreach(var part in parts.SkipLast(1))parent=parent![part]!;parent![parts[^1]]=value;return n.Deserialize<EsDailyStrategySnapshot>(EsDailySnapshotJson.CreateOptions())!;}
 [Fact]public void Exact_template_and_identity_only_delta_are_allowed(){var s=Original()[0];Assert.Empty(FinancialMaterializedWhitelistRules.Require(s,s));var a=Change(s,"/identity/evaluationScopeId",JsonValue.Create("NewOwnedRun"));Assert.Equal(new[]{"/identity/evaluationScopeId"},FinancialMaterializedWhitelistRules.Require(s,a));}
 [Theory]
 [InlineData("/configuration/value/enabled/value/value","false")]
 [InlineData("/catalog/value/permittedWaveRegime/value","\"Down\"")]
 [InlineData("/catalog/value/permittedOrderBias/value","\"Bearish\"")]
 [InlineData("/configuration/value/signalMaximumAge/value/exactText","\"999\"")]
 [InlineData("/observationCut/value/signalCreatedNs/value/exactText","\"1793802780000000001\"")]
 [InlineData("/configuration/status","\"Unavailable\"")]
 [InlineData("/catalog/value/esPermitted/value/value","false")]
 [InlineData("/financialObservation/value/cash/value/exactText","\"99999\"")]
 [InlineData("/extensions/ES.Daily.ResolvedFundingRecipe.v1/value/suppliesTradingAuthority/value","true")]
 public void Unlisted_decision_boolean_enum_window_time_numeric_tag_changes_reject(string path,string json){var s=Original()[0];Assert.ThrowsAny<Exception>(()=>FinancialMaterializedWhitelistRules.Require(s,Change(s,path,JsonNode.Parse(json))));}
 [Fact]public void Adding_unknown_fields_is_not_a_permitted_identity_delta(){var s=Original()[0];var n=JsonSerializer.SerializeToNode(s,EsDailySnapshotJson.CreateOptions())!;n["extensions"]!["NewStrategyEligibility"]=JsonNode.Parse("{\"type\":\"Boolean\",\"value\":true}");Assert.Throws<InvalidDataException>(()=>FinancialMaterializedWhitelistRules.Require(s,n.Deserialize<EsDailyStrategySnapshot>(EsDailySnapshotJson.CreateOptions())!));}
 static WorkerPinnedFile Pin(string p)=>new(p,1,new('a',64));
 [Fact]public void Action_identity_order_raw_and_time_are_preserved_while_group_binding_changes_only()
 {
  var s=Original();var subject=new FinancialOwnedSubject(Guid.NewGuid(),1,Guid.NewGuid(),Guid.NewGuid(),"Source","Portfolio","Fund","Account","ES20261218");var template=Pin("template");var snapshots=Pin("snapshots");var raw=Pin("raw");var map=s.Select(x=>new FinancialMaterializedEvaluation(x.Identity.EvaluationId,x.Identity.EvaluationId,x.Identity.StrategyCode)).ToImmutableArray();var d=new FinancialMaterializedCaseDescriptor(1,"FinancialMaterializedCaseDescriptor.v1",subject,template,Pin("tape"),snapshots,Pin("actions"),Pin("export"),Pin("prefix"),Pin("diff"),map);
  var a=new FinancialMaterializedAction(Guid.NewGuid(),1407,1793802780000001000,0,s[0].Identity.GroupId,"ExplicitSnapshotCaseAction");var authored=new FinancialMaterializedActionTape(1,"FinancialSnapshotActionTape.v1","SyntheticControlled",subject,template,raw,[a]);var actual=authored;FinancialMaterializedActionRules.Require(authored,actual,d,s,s);
  foreach(var bad in new[]{a with{ActionId=Guid.NewGuid()},a with{OriginalRawOrdinal=1408},a with{SourceAvailableNs=a.SourceAvailableNs+1},a with{ActionSequence=1},a with{TriggerKind="NativeIti"},a with{GroupId="foreign"}})Assert.Throws<InvalidDataException>(()=>FinancialMaterializedActionRules.Require(authored,actual with{Actions=[bad]},d,s,s));
  var report=new FinancialMaterializedWhitelistDiff(1,"FinancialMaterializedWhitelistDiff.v1",subject,template,snapshots,map.Select(x=>new FinancialMaterializedEvaluationDiff(x.TemplateEvaluationId,x.MaterializedEvaluationId,[])).ToImmutableArray());FinancialMaterializedDiffRules.Require(report,d,s,s);var badRows=report.Evaluations.SetItem(0,report.Evaluations[0] with{ChangedPaths=["/identity/groupId","/identity/groupId"]});Assert.Throws<InvalidDataException>(()=>FinancialMaterializedDiffRules.Require(report with{Evaluations=badRows},d,s,s));
 }
}

