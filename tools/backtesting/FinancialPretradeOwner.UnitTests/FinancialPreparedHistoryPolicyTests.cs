using Ifm.FinancialPretradeOwner;
using Ifm.ResearchNormalPreparation;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using System.Net.Sockets;
using System.Reflection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using System.Text.Json;
using TomasAI.IFM.Domain.Portfolio.Shared.Commands;
using TomasAI.IFM.Domain.Portfolio.Shared.Identities;

[assembly: CollectionBehavior(DisableTestParallelization=true)]

public sealed class FinancialPreparedHistoryPolicyTests
{
 const string Route="nats://127.0.0.1:14222/original-private-runtime";
 static readonly Guid Run=Guid.Parse("f0ebadb2-d731-4b23-9c89-49f0e0f9a830");
 static string Root(){var p=new DirectoryInfo(AppContext.BaseDirectory);while(p is not null&&!Directory.Exists(Path.Combine(p.FullName,"tools/backtesting")))p=p.Parent;return p!.FullName;}
 static ResearchPreparationRecipe Recipe()=>WorkerV2Files.ReadJson<ResearchPreparationRecipe>(Path.Combine(Root(),".artifacts/w04/private/components/f3-financial-pretrade-d524d4eea697494fb04d6cdff9e2e37e/runtime/runs/68c8a4fbed5e7cbe19ff9301fd0f97d2/financial-inputs/financial-preparation-recipe.json"),1048576);
 static CaseAccessSession Open(IEnumerable<NormalOwnedNatsContract> rules)=>new(new(1,new(Run,1,1,new('a',64),new('b',64)),[new("nats-application","connect",Route)],NatsRules:rules.Select(x=>new CaseAccessNatsRule(Route,x.Operation,x.Pattern)).ToArray()),()=>{});
 [Fact]public void Actual_denied_import_is_declared_for_all_and_only_original_historical_rows()
 {
  var recipe=Recipe();var rules=FinancialPreparedHistoryRoster.Build(recipe,Run);
  Assert.Equal(1035,rules.Length);Assert.Equal(399,rules.Count(r=>r.Pattern.StartsWith("Command.EsDailyStrategySessionCommand.ImportEsDailyArchiveSession.",StringComparison.Ordinal)));
  Assert.DoesNotContain(rules,r=>r.Pattern.Contains('*')||r.Pattern.Contains('>'));
  var first="Command.EsDailyStrategySessionCommand.ImportEsDailyArchiveSession."+Run.ToString("N")+"/2026-05-01/ES20260618/RawWithInitialBarCalibration.v1";
  Assert.Equal(first,rules[0].Pattern);
  using(var access=Open(rules))foreach(var r in rules)access.RequireNats(Route,r.Operation,r.Pattern);
  foreach(var subject in new[]{first.Replace(Run.ToString("N"),Guid.NewGuid().ToString("N")),first.Replace("2026-05-01","2026-04-30"),first.Replace("ES20260618","ES20261218"),first.Replace("RawWithInitialBarCalibration.v1","CompletedSecondBars.v1"),first.Replace("Command.","Function."),first.Replace("ImportEsDailyArchiveSession","ObserveEsDailyFrames"),first+".extra","Command.EsDailyTradeExecutionCommand.SubmitEsDailyTrade."+Run.ToString("N")})
   foreach(var op in new[]{"request","publish","deliver"}){using var access=Open(rules);Assert.Equal("ACCESS.NATS.UNDECLARED_RESOURCE",Assert.Throws<CaseAccessException>(()=>access.RequireNats(Route,op,subject)).Code);}
  using(var access=Open(rules))Assert.Throws<CaseAccessException>(()=>access.RequireNats(Route+"-foreign","request",first));
 }
 [Fact]public void Selected_actual_socket_requires_and_accepts_import_PUB_HPUB_and_delivery()
 {
  var rules=FinancialPreparedHistoryRoster.Build(Recipe(),Run);var installed=typeof(NormalEffectAccess).GetField("installed",BindingFlags.Static|BindingFlags.NonPublic)!;Assert.Null(installed.GetValue(null));
  var outer=typeof(NatsAuditedSocketFactory);var connectionType=outer.GetNestedType("AuditedConnection",BindingFlags.NonPublic)!;var state=outer.GetNestedType("WireState",BindingFlags.NonPublic)!;
  var outgoing=connectionType.GetMethod("Outgoing",BindingFlags.NonPublic|BindingFlags.Instance)!;var incoming=connectionType.GetMethod("Incoming",BindingFlags.NonPublic|BindingFlags.Instance)!;
  using var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);using var access=Open(rules);
  var connection=Activator.CreateInstance(connectionType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,[socket,new NatsAuditSocketIdentity("unitserver","original-private-runtime","unitaccount","_INBOX.IFM_FINANCIAL.unit"),Route],null)!;
  connectionType.GetField("authenticatedInfo",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(connection,true);
  NormalEffectAccess.Install(access);try{foreach(var subject in rules.Select(r=>r.Pattern).Distinct()){if(subject.StartsWith("Command.",StringComparison.Ordinal))NormalEffectAccess.RequireNats(Route,"request",subject);else NormalEffectAccess.RequireNats(Route,"stream-subject",subject);outgoing.Invoke(connection,[("PUB "+subject+" 0").Split(' '),Activator.CreateInstance(state,true)!,true]);outgoing.Invoke(connection,[("HPUB "+subject+" 12 12").Split(' '),Activator.CreateInstance(state,true)!,true]);incoming.Invoke(connection,[("MSG "+subject+" 1 0").Split(' '),Activator.CreateInstance(state,true)!]);}}finally{installed.SetValue(null,null);}
  Assert.False(access.Snapshot().Faulted);
 }
 [Fact]public void Exact_selected_child_roster_reproduces_missing_contract_then_only_original_import_scope_is_added()
 {
  var path=Path.Combine(Root(),".artifacts/financial-current-workflow-v14/child/child-package.json");var bytes=WorkerV2Files.Read(path,16777216);
  var original=CompiledFinancialRoster.Build(new(path,bytes.Length,WorkerV2Files.Hash(bytes)),Route,Run,1,new("IFM-BACKTEST-ESDAILY-QUALIFICATION",101,701));
  var addition=FinancialPreparedHistoryRoster.Build(Recipe(),Run);
  CaseAccessSession Actual(bool include)=>new(new(1,new(Run,1,1,new('a',64),new('b',64)),[new("nats-application","connect",Route)],NatsRules:original.Concat(include?addition.Select(x=>new CaseAccessNatsRule(Route,x.Operation,x.Pattern)):[]).ToArray()),()=>{});
  using(var before=Actual(false))Assert.Equal("ACCESS.NATS.UNDECLARED_RESOURCE",Assert.Throws<CaseAccessException>(()=>before.RequireNats(Route,"request",addition[0].Pattern)).Code);
  using(var after=Actual(true))foreach(var r in addition)after.RequireNats(Route,r.Operation,r.Pattern);
  foreach(var subject in new[]{addition[0].Pattern.Replace("2026-05-01","2026-04-30"),addition[0].Pattern.Replace(Run.ToString("N"),Guid.NewGuid().ToString("N")),addition[0].Pattern.Replace("Command.","Function."),addition[0].Pattern.Replace("ES20260618","ES20261218")})
  {using var denied=Actual(true);Assert.Throws<CaseAccessException>(()=>denied.RequireNats(Route,"request",subject));}
 }
 [Fact]public void Catalog_addresses_equal_actual_normal_factory_keys_for_all_four_strategy_graphs()
 {
  var recipe=Recipe();var actual=FinancialPreparedHistoryRoster.CatalogKeys(recipe).ToHashSet();Assert.Equal(28,actual.Count);
  foreach(var product in new[]{1,1742})foreach(var exchange in new[]{"CME","XCME"})
  {
   var normal=Enum.GetValues<EsDailyStrategyKind>().SelectMany(k=>EsDailyExecutionCatalog.Create(k,product,exchange,recipe.StopRiskPolicy).Definitions.Select(d=>d.Key)).ToHashSet();Assert.True(normal.SetEquals(actual));
  }
 }
 [Fact]public void Dynamic_projection_outcomes_are_bound_to_exact_sets_assignment_catalog_and_Event_namespace()
 {
  var recipe=Recipe();var rules=FinancialPreparedHistoryRoster.Build(recipe,Run);var account=recipe.AccountAlias;
  var assignment=new ParameterAssignmentEntityId(EsDailyParameterScopeModel.AssignmentId(EsDailyParameterScopeModel.Create(account,recipe.FundId,recipe.PortfolioId))).Format();
  Assert.Contains(rules,r=>r.Pattern=="Event.ParameterAssignmentEvent.ParameterAssignmentAssignedComplete."+assignment);
  var other=FinancialPreparedHistoryRoster.Build(recipe with{AccountAlias=account+"-foreign"},Run).First(r=>r.Pattern.Contains("ParameterAssignmentAssignedComplete",StringComparison.Ordinal)).Pattern;
  var eventSubject=rules.First(r=>r.Pattern.StartsWith("Event.ParameterSetEvent.",StringComparison.Ordinal)).Pattern;
  var catalog=rules.First(r=>r.Pattern.StartsWith("Command.StrategyCatalogCommand.SaveDraft.",StringComparison.Ordinal)).Pattern;
  foreach(var subject in new[]{other,eventSubject.Replace("Event.","Notify."),eventSubject.Replace("Event.","Realtime."),eventSubject[..eventSubject.LastIndexOf('.')]+"."+Guid.NewGuid().ToString("N"),eventSubject.Replace("ParameterSetCreatedComplete","ParameterSetRenamedComplete"),catalog.Replace("Command.","Function."),catalog[..^1]+"2",catalog.Replace("SaveDraft","Retire")})
  {using var denied=Open(rules);Assert.Throws<CaseAccessException>(()=>denied.RequireNats(Route,"publish",subject));}
  Assert.DoesNotContain(rules,r=>r.Pattern.Contains("ImportEsDailyArchiveSessionComplete",StringComparison.Ordinal)||r.Pattern.Contains("ImportEsDailyArchiveSessionFail",StringComparison.Ordinal));
 }
 [Fact]public void Actual_v15_first_denial_is_Command_Publish_and_Event_fallback_does_not_grant_it()
 {
  var path=Path.Combine(Root(),".artifacts/w04/private/components/f3-financial-pretrade-c8ffb55b561e49be864ec4cd335ca4fe/runtime/runs/34b3f209fca89423f534ad3638fc6752/financial-pretrade-protocol/access-policy.json");
  using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);var original=JsonSerializer.Deserialize<CaseAccessPolicy>(file,WorkerV2Files.Json)!;
  const string actual="Command.StrategyCatalogCommand.Publish.1-76f5bf2e131509e6c2bc2afa42560253-1";var route=original.NatsRules![0].Route;
  var target=route+"/request/"+Uri.EscapeDataString(actual);Assert.Equal("3cc7001731a17b138f1aa56c418222d8f129208722b038ef58d3ccee5a0b7141",WorkerV2Files.Hash(System.Text.Encoding.UTF8.GetBytes(target)));
  Assert.Contains(original.NatsRules,r=>r.Operation=="event-actor"&&r.Pattern=="Event.StrategyCatalogCommand.Publish.>");
  using(var denied=new CaseAccessSession(original,()=>{}))Assert.Throws<CaseAccessException>(()=>denied.RequireNats(route,"request",actual));
  var addition=FinancialPreparedHistoryRoster.Build(Recipe(),original.Subject.RunId).Select(r=>new CaseAccessNatsRule(route,r.Operation,r.Pattern));
  using var after=new CaseAccessSession(original with{NatsRules=original.NatsRules.Concat(addition).Distinct().ToArray()},()=>{});foreach(var op in new[]{"request","publish","deliver"})after.RequireNats(route,op,actual);
 }
 [Fact]public void All_required_normal_preparation_commands_and_queries_have_actual_request_publish_and_delivery_rights()
 {
  var recipe=Recipe();var path=Path.Combine(Root(),".artifacts/financial-current-workflow-v14/child/child-package.json");var bytes=WorkerV2Files.Read(path,16777216);
  var rules=CompiledFinancialRoster.Build(new(path,bytes.Length,WorkerV2Files.Hash(bytes)),Route,Run,1,new(recipe.AccountAlias,recipe.PortfolioId,recipe.FundId)).Concat(FinancialPreparedHistoryRoster.Build(recipe,Run).Select(r=>new CaseAccessNatsRule(Route,r.Operation,r.Pattern))).ToArray();
  using var access=new CaseAccessSession(new(1,new(Run,1,1,new('a',64),new('b',64)),[new("nats-application","connect",Route)],NatsRules:rules),()=>{});
  void Require(string kind,string actor,string verb,string entity){var subject=kind+"."+actor+"."+verb+"."+entity;foreach(var operation in new[]{"request","publish","deliver"})access.RequireNats(Route,operation,subject);}
  var history=new EsDailyHistoryEntityId(Run,"RawWithInitialBarCalibration.v1");
  Require("Command",AcceptEsDailyHistorySessionCommand.Actor,AcceptEsDailyHistorySessionCommand.Verb,history.Format());
  Require("Command",CalculateEsDailyGuardCommand.Actor,CalculateEsDailyGuardCommand.Verb,history.Format());
  Require("Query",GetEsDailyHistoryQuery.Actor,GetEsDailyHistoryQuery.Verb,history.Format());
  foreach(var id in Enum.GetValues<EsDailyStrategyKind>().Select(k=>EsDailyExecutionCatalog.Id("strategy/"+k)).Append(EsDailyExecutionCatalog.Id("filter")).Append(EsDailyExecutionCatalog.Id("guard")).Append(Run))
  {
   var entity=new ParameterSetEntityId(id).Format();Require("Command",CreateParameterSetCommand.Actor,CreateParameterSetCommand.Verb,entity);Require("Command",SaveParameterDraftCommand.Actor,SaveParameterDraftCommand.Verb,entity);Require("Command",PublishParameterVersionCommand.Actor,PublishParameterVersionCommand.Verb,entity);
  }
  var assignment=new ParameterAssignmentEntityId(EsDailyParameterScopeModel.AssignmentId(EsDailyParameterScopeModel.Create(recipe.AccountAlias,recipe.FundId,recipe.PortfolioId))).Format();Require("Command",AssignParameterVersionCommand.Actor,AssignParameterVersionCommand.Verb,assignment);
  Require("Query",GetParameterCommandEvidenceQuery.Actor,GetParameterCommandEvidenceQuery.Verb,"none");
  foreach(var key in FinancialPreparedHistoryRoster.CatalogKeys(recipe))foreach(var verb in new[]{SaveStrategyCatalogDraftCommand.Verb,PublishStrategyCatalogVersionCommand.Verb})Require("Command",StrategyCatalogLifecycleCommand.Actor,verb,StrategyCatalogLifecycleCommand.Address(key).Format());
  var p=new PortfolioId(recipe.PortfolioId).Format();
  foreach(var verb in new[]{CreatePortfolioCommand.Verb,AddFundToPortfolioCommand.Verb,DelegateFundAllocationCommand.Verb,DelegateFundRiskEnvelopeCommand.Verb,ChangePortfolioOperatingStateCommand.Verb})Require("Command",CreatePortfolioCommand.Actor,verb,p);
  var blueprint=WorkerV2Files.ReadJson<Ifm.SnapshotFinancialCaseSetup.FinancialCaseSetupBlueprint>(Path.Combine(Root(),".artifacts/sp12/financial-case-setup-v1/data/morning-bull-setup-blueprint.json"),1048576);
  var policyId=new PortfolioFinancialPolicyId(recipe.PortfolioId,blueprint.Recipe.PolicyId).Format();
  foreach(var verb in new[]{CreatePortfolioFinancialPolicyCommand.Verb,ActivateAndAssignPortfolioFinancialPolicyCommand.Verb})Require("Command",CreatePortfolioFinancialPolicyCommand.Actor,verb,policyId);
  var fund=new PortfolioFundId(recipe.PortfolioId,recipe.FundId).Format();foreach(var verb in new[]{CreateFundMandateCommand.Verb,AssignTradeTemplateCommand.Verb,ChangeFundOperatingStateCommand.Verb})Require("Command",CreateFundMandateCommand.Actor,verb,fund);
 }
 [Fact]public async Task Actual_normal_startup_clients_construct_only_request_routes_admitted_by_the_complete_policy()
 {
  var recipe=Recipe();var path=Path.Combine(Root(),".artifacts/financial-current-workflow-v14/child/child-package.json");var bytes=WorkerV2Files.Read(path,16777216);
  var rules=CompiledFinancialRoster.Build(new(path,bytes.Length,WorkerV2Files.Hash(bytes)),Route,Run,1,new(recipe.AccountAlias,recipe.PortfolioId,recipe.FundId)).Concat(FinancialPreparedHistoryRoster.Build(recipe,Run).Select(r=>new CaseAccessNatsRule(Route,r.Operation,r.Pattern))).ToArray();
  using var access=new CaseAccessSession(new(1,new(Run,1,1,new('a',64),new('b',64)),[new("nats-application","connect",Route)],NatsRules:rules),()=>{});
  foreach(var vector in await FinancialActualStartupApiVectors.CaptureAsync())foreach(var operation in new[]{"request","publish","deliver"})
  {try{access.RequireNats(Route,operation,vector.Subject);}catch(Exception e){throw new InvalidDataException(vector.Step+"/"+operation+"/"+vector.Subject,e);}}
 }
 [Theory][InlineData("ES20260618.*")][InlineData("ES2026061>")][InlineData("ESABCDEF12")]
 public void Original_recipe_cannot_create_wildcard_contract_permissions(string contract)
 {var r=Recipe();r=r with{Rows=r.Rows.Select((x,i)=>i==0?x with{Contract=contract}:x).ToArray()};Assert.Throws<InvalidDataException>(()=>FinancialPreparedHistoryRoster.Build(r,Run));}
 [Fact]public void Reference_preparation_grants_only_the_required_Function_and_exact_query_routes()
 {
  var rules=FinancialReferencePreparationRoster.Build();Assert.Equal(15,rules.Length);
  using(var access=Open(rules))foreach(var r in rules)access.RequireNats(Route,r.Operation,r.Pattern.Replace("*",Guid.NewGuid().ToString("N"),StringComparison.Ordinal));
  var operation=Guid.NewGuid().ToString("N");foreach(var subject in new[]{"Command.PortfolioReferenceValidationFunction.ValidatePortfolioReference."+operation,"Function.PortfolioReferenceValidationFunction.Other."+operation,"Function.PortfolioReferenceValidationFunction.ValidatePortfolioReference."+operation+".extra","Function.OtherFunction.ValidatePortfolioReference."+operation,"Query.LookupTypeQuery.GetLookupTypes.all","Query.ReferenceQuery.GetLookupTypes.none","Query.ReferenceQuery.GetNextSeedId.none"})
  {using var access=Open(rules);Assert.Throws<CaseAccessException>(()=>access.RequireNats(Route,"request",subject));}
  using(var access=Open(rules))Assert.Throws<CaseAccessException>(()=>access.RequireNats(Route+"-foreign","request","Function.PortfolioReferenceValidationFunction.ValidatePortfolioReference."+operation));
  Assert.DoesNotContain(rules,r=>r.Pattern.Contains('>'));
 }
 [Fact]public void Normal_Futures_Change_and_projection_routes_are_exactly_the_original_current_contract()
 {
  var rules=FinancialFuturesReferenceRoster.Build(Recipe().Contract);Assert.Equal(12,rules.Length);
  const string subject="Command.FuturesContractCommand.Change.ES20261218.ES.20261218";Assert.Contains(rules,r=>r.Pattern==subject&&r.Operation=="request");
  using(var access=Open(rules))foreach(var r in rules)access.RequireNats(Route,r.Operation,r.Pattern);
  foreach(var s in new[]{subject.Replace(".Change.",".Add."),subject.Replace(".Change.",".Remove."),subject.Replace("ES20261218","ES20270319"),subject.Replace(".ES.",".VX."),subject.Replace("Command.","Function."),"Notify.FuturesContractEvent.ChangedComplete.ES20261218.ES.20261218",subject+".extra"})
  {using var access=Open(rules);Assert.Throws<CaseAccessException>(()=>access.RequireNats(Route,"publish",s));}
  Assert.DoesNotContain(rules,r=>r.Pattern.Contains('*')||r.Pattern.Contains('>'));
 }
}
