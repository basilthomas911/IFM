using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;
public sealed class BacktestingRoutedOutcomeTests
{
 static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){Converters={new JsonStringEnumConverter()}};
 static JsonElement Wire(object x)=>JsonSerializer.SerializeToElement(x,Json);
 static BacktestingResidentRunContext Run()=>new(Guid.NewGuid(),1,Guid.NewGuid(),1,["MorningBull"],new(Guid.NewGuid(),new(2026,11,4),new(2026,11,4),100000,new('a',64),new('b',64))){SourceEpoch=Guid.NewGuid()};
 static EsDailyRuntimeGroup Group(BacktestingResidentRunContext run,EsDailyRouteKind kind,EsDailyStrategyCode? strategy=null,long? generated=1793802600000000000)
 {
  var trigger=new EsDailySnapshotCaptureTrigger("RouterTests",run.RunId.ToString("D"),Guid.NewGuid(),run.SourceEpoch.ToString("D"),1,generated,generated,GeneratedNs:generated);
  return new EsDailyRuntimeCaptureOwner().Capture(trigger,null,new EsDailyRuntimePreparedContext(Array.Empty<EsDailyStrategySnapshot>()),null,null,null,routing:new(kind,"ROUTER.TEST",kind==EsDailyRouteKind.Error?"Strategy Error — Routing: missing required evidence.":"No Trade. Broker operation is pending.",strategy,kind==EsDailyRouteKind.Selected?EsDailyRoutePurpose.Entry:null,7));
 }
 static EsDailyRuntimeGroupResult Result(EsDailyRuntimeGroup group)
 {
  ImmutableArray<EsDailyRuntimeDecision> decisions=group.Snapshots.IsEmpty?[]:[new(){Snapshot=group.Snapshots[0],Operator=EsDailyOperator.RegimeDiscovery,BusinessDecision=EsDailyBusinessDecision.NotEligible,ReasonCode="UNIT.NO_TRADE",Explanation="No Trade. Actual source does not meet the required regime."}];return new(group,decisions,4096);
 }
 static EsDailyRuntimeGroupResult Approved(EsDailyRuntimeGroup group)
 {
  var list=ImmutableArray.CreateBuilder<EsDailyRuntimeDecision>();foreach(var stage in Enum.GetValues<EsDailyOperator>()){var business=stage switch{EsDailyOperator.RegimeDiscovery or EsDailyOperator.MarketCondition=>EsDailyBusinessDecision.Eligible,EsDailyOperator.TradeSelection=>EsDailyBusinessDecision.Selected,EsDailyOperator.OrderComposition=>EsDailyBusinessDecision.Composed,_=>EsDailyBusinessDecision.RiskApproved};list.Add(new(){Snapshot=group.Snapshots[0],Operator=stage,BusinessDecision=business,ReasonCode="UNIT.CONTINUE",Explanation="Actual stage continued.",Previous=list.ToImmutable()});}return new(group,list.ToImmutable(),4096);
 }
 static BacktestingResidentOutput Output(BacktestingResidentRunContext run,ImmutableArray<BacktestingResidentRuntimeBatch> batches)
 {
  var now=DateTimeOffset.UtcNow;return new(new(run.RunId,1,1,Guid.NewGuid(),"Completed",new('a',64),"","","Unit",now,now,true),run.PreparedSessionId,1,run.Strategies,"Completed","NotRequested",null,null,SessionDate:new(2026,11,4),SourceEpoch:run.SourceEpoch){RuntimeView=new(run.RunId,1,1,run.SourceEpoch,8192,batches,false)};
 }
 [Theory][InlineData(EsDailyRouteKind.Error,"StrategyError")][InlineData(EsDailyRouteKind.BlockedNoTrade,"NoTrade")]
 public void Live_and_materialized_rows_keep_exact_routing_explanation_without_operator_decisions(EsDailyRouteKind kind,string terminal)
 {
  var run=Run();var group=Group(run,kind);var batch=new BacktestingResidentRuntimeBatch(1,Result(group));var output=Output(run,[batch]);
  var live=Wire(BacktestingResidentDisplayProjection.Display(output));var row=live.GetProperty("rows")[0];Assert.Equal(1,live.GetProperty("totalRows").GetInt32());Assert.Equal(terminal,row.GetProperty("terminalState").GetString());Assert.Empty(row.GetProperty("operators").EnumerateArray());Assert.Equal(group.Routing!.Description,row.GetProperty("terminalExplanation").GetString());Assert.Empty(live.GetProperty("snapshot").GetProperty("rows")[0].GetProperty("actors").EnumerateArray());
  var wire=BacktestingResidentRuntimeExport.UncachedBatch(batch);Assert.Empty(wire.Snapshots);Assert.Empty(wire.Decisions);Assert.Equal(group.Routing,wire.Routing!.Result);
  var reloaded=output with{RuntimeView=null,View=new(run.RunId,1,1,run.SourceEpoch,0,[wire],false)};var saved=Wire(BacktestingResidentDisplayProjection.Display(reloaded));Assert.Equal(row.GetProperty("terminalExplanation").GetString(),saved.GetProperty("rows")[0].GetProperty("terminalExplanation").GetString());
  var detail=Wire(BacktestingResidentDisplayProjection.Workflow(reloaded,group.GroupId,null));Assert.Empty(detail.GetProperty("decisions").EnumerateArray());Assert.Empty(detail.GetProperty("snapshots").EnumerateArray());Assert.Empty(detail.GetProperty("operators").EnumerateArray());Assert.Equal(group.Trigger.OriginalTriggerId,detail.GetProperty("originalTriggerId").GetGuid());
 }
 [Fact]public void Pagination_uses_actual_one_or_zero_snapshot_shapes_not_groups_times_four()
 {
  var run=Run();var selected=Group(run,EsDailyRouteKind.Selected,EsDailyStrategyCode.MorningBull);var blocked=Group(run,EsDailyRouteKind.BlockedNoTrade);var error=Group(run,EsDailyRouteKind.Error);
  var batches=ImmutableArray.Create(new BacktestingResidentRuntimeBatch(1,Result(selected)),new(2,Result(blocked)),new(3,Result(error)));var buffer=new BacktestingResidentResultBuffer(run,()=>{});foreach(var b in batches)buffer.PublishRuntime(b);Assert.Equal(3,buffer.RuntimeView(1,false)!.Batches.Length);
  var output=Output(run,batches);var page=Wire(BacktestingResidentDisplayProjection.Display(output,1,1));Assert.Equal(3,page.GetProperty("totalRows").GetInt32());Assert.Equal(2,page.GetProperty("rows")[0].GetProperty("rowSequence").GetInt64());Assert.Equal(2,page.GetProperty("nextAfterRow").GetInt64());Assert.Single(page.GetProperty("rows").EnumerateArray());
 }
 [Fact]public void Pending_status_replaces_same_workflow_only_with_original_decisions_and_bounded_memory()
 {
  var run=Run();var group=Group(run,EsDailyRouteKind.Selected,EsDailyStrategyCode.MorningBull);var original=Approved(group);var pending=original with{FinancialHandoff=new("Pending",group.GroupId,"Awaiting broker acceptance")};var buffer=new BacktestingResidentResultBuffer(run,()=>{});buffer.PublishRuntime(new(1,pending));var frozen=buffer.RuntimeView(1,false)!;
  var blocked=Result(Group(run,EsDailyRouteKind.BlockedNoTrade));buffer.PublishRuntime(new(2,blocked));
  var accepted=original with{FinancialHandoff=new("Accepted",group.GroupId,"broker-ticket-1")};buffer.PublishRuntime(new(1,accepted));var current=buffer.RuntimeView(2,false)!;Assert.Equal(2,current.Batches.Length);Assert.Equal("Pending",frozen.Batches[0].Result.FinancialHandoff!.Phase);Assert.Equal("Accepted",current.Batches[0].Result.FinancialHandoff!.Phase);Assert.Same(original.Decisions[0],current.Batches[0].Result.Decisions[0]);Assert.Equal(accepted.ReservedBytes+blocked.ReservedBytes,current.ReservedBytes);Assert.Throws<InvalidDataException>(()=>buffer.PublishRuntime(new(1,accepted)));
 }
 [Fact]public void Pending_replacement_cannot_change_operator_decisions_or_group()
 {
  var run=Run();var group=Group(run,EsDailyRouteKind.Selected,EsDailyStrategyCode.MorningBull);var result=Approved(group);var buffer=new BacktestingResidentResultBuffer(run,()=>{});buffer.PublishRuntime(new(1,result with{FinancialHandoff=new("Pending",group.GroupId)}));var fake=result with{Decisions=result.Decisions.SetItem(0,result.Decisions[0] with{Explanation="Rewritten"}),FinancialHandoff=new("Failed",group.GroupId,"Technical failure")};Assert.Throws<InvalidDataException>(()=>buffer.PublishRuntime(new(1,fake)));Assert.Equal("Pending",buffer.RuntimeView(1,false)!.Batches[0].Result.FinancialHandoff!.Phase);
 }
 [Theory][InlineData("Failed","StrategyError")][InlineData("Unknown","StrategyError")][InlineData("Rejected","NoTrade")][InlineData("Pending","Pending")]
 public void Financial_submission_status_is_displayed_truthfully_without_creating_an_extra_pipeline_decision(string phase,string expected)
 {
  var run=Run();var group=Group(run,EsDailyRouteKind.Selected,EsDailyStrategyCode.MorningBull);var result=Approved(group) with{FinancialHandoff=new(phase,group.GroupId,"Actual owner submission response")};var page=Wire(BacktestingResidentDisplayProjection.Display(Output(run,[new(1,result)])));Assert.Equal(expected,page.GetProperty("rows")[0].GetProperty("terminalState").GetString());Assert.Equal(5,page.GetProperty("rows")[0].GetProperty("operators").GetArrayLength());
 }
 [Fact]public void Routing_counts_survive_normal_binary_saved_metadata_codec_without_fake_finalized_snapshots()
 {
  var run=Run();var output=Output(run,[new(1,Result(Group(run,EsDailyRouteKind.Error)))]);var audit=new BacktestingResidentAuditStatus(run.RunId,run.SourceEpoch,"Complete",0,1,0,0,0){AuditEncodingVersion="EsDaily.BinaryAudit.MessagePack.v1"};var save=new BacktestingResidentSaveSnapshot(output.Run,run.PreparedSessionId,1,run.Strategies,"Completed",null,null,new(),run.Input,[]){SourceEpoch=run.SourceEpoch,RuntimeView=output.RuntimeView,AuditStatus=audit};var captured=BacktestingResidentSavedResultCapture.Capture(save);var restored=BacktestingResidentSavedResultCodec.Decode(BacktestingResidentSavedResultCodec.Encode(captured));Assert.Equal(1,restored.DurableReferences.ExpectedRoutingRecords);Assert.Equal(0,restored.DurableReferences.ExpectedSnapshots);Assert.Equal(0,restored.DurableReferences.ExpectedDecisions);Assert.Equal(0,restored.DurableReferences.ExpectedFinalized);
 }
 [Fact]public void None_has_no_grid_row_or_result_buffer_admission()
 {
  var run=Run();var group=Group(run,EsDailyRouteKind.None);var batch=new BacktestingResidentRuntimeBatch(1,Result(group));Assert.Empty(Wire(BacktestingResidentDisplayProjection.Display(Output(run,[batch]))).GetProperty("rows").EnumerateArray());Assert.Throws<InvalidDataException>(()=>new BacktestingResidentResultBuffer(run,()=>{}).PublishRuntime(batch));
 }
 [Fact]public void Routing_error_missing_generated_time_does_not_invent_a_datetime()
 {
  var run=Run();var batch=new BacktestingResidentRuntimeBatch(1,Result(Group(run,EsDailyRouteKind.Error,generated:null)));var row=Wire(BacktestingResidentDisplayProjection.Display(Output(run,[batch]))).GetProperty("rows")[0];Assert.Equal(JsonValueKind.Null,row.GetProperty("timeUtc").ValueKind);Assert.Equal("StrategyError",row.GetProperty("terminalState").GetString());
 }
 [Theory][InlineData(EsDailyRouteKind.Error)][InlineData(EsDailyRouteKind.BlockedNoTrade)]
 public async Task File_archive_roundtrip_preserves_routing_context_with_zero_snapshot_and_decision_parts(EsDailyRouteKind kind)
 {
  var run=Run();var output=Output(run,[new(1,Result(Group(run,kind)))]);var s=new BacktestingResidentSaveSnapshot(output.Run,run.PreparedSessionId,1,run.Strategies,"Completed",null,null,new(),run.Input,[]){SourceEpoch=run.SourceEpoch,RuntimeView=output.RuntimeView};var directory=Path.Combine(Path.GetTempPath(),"ifm-router-tests-"+Guid.NewGuid().ToString("N"));
  var artifact=await BacktestingResidentMultipartArchive.SaveAsync(directory,s,default);var final=Path.Combine(BacktestingResidentMultipartArchive.Target(directory,run.RunId,1),artifact.Sha256+".archive");var restored=new List<BacktestingResidentResultBatch>();await BacktestingResidentMultipartArchive.ReadDirectoryAsync(final,run.RunId,1,artifact,(b,_)=>{restored.Add(b);return ValueTask.CompletedTask;},default);Assert.Single(restored);Assert.Equal(kind,restored[0].Routing!.Result.Kind);Assert.Empty(restored[0].Snapshots);Assert.Empty(restored[0].Decisions);
 }
 [Fact]public void Routing_archive_scope_validation_rejects_foreign_epoch_and_fake_snapshots()
 {
  var run=Run();var group=Group(run,EsDailyRouteKind.Error);var batch=BacktestingResidentRuntimeExport.UncachedBatch(new(1,Result(group)));Assert.Throws<InvalidDataException>(()=>BacktestingResidentMultipartArchive.RequireScopedBatch(batch with{Routing=batch.Routing! with{SourceEpoch=Guid.NewGuid().ToString("D")}},1,run.RunId,run.SourceEpoch,group.GroupId,[]));Assert.Throws<InvalidDataException>(()=>BacktestingResidentMultipartArchive.RequireBatch(batch with{Routing=batch.Routing! with{Result=new(EsDailyRouteKind.Selected,"x","y",EsDailyStrategyCode.MorningBull)}},1));
 }
 [Theory][InlineData(EsDailyRouteKind.Error)][InlineData(EsDailyRouteKind.BlockedNoTrade)]
 public void Binary_routing_envelope_roundtrip_preserves_only_real_route_and_validates_scope(EsDailyRouteKind kind)
 {
  var run=Run();var group=Group(run,kind);var routing=EsDailyRoutingObservation.Capture(group.GroupId,group.Trigger,group.Routing!);var scope=new EsDailyBinaryAuditScope(group.Trigger.Namespace,group.Trigger.EvaluationScopeId,run.SourceEpoch);using var buffer=new EsDailyBinaryAuditBuffer(4096);var slice=EsDailyBinaryAuditCodec.EncodeInto(buffer,routing);var restored=EsDailyBinaryAuditCodec.Decode<EsDailyRoutingObservation>(buffer.Slice(slice));Assert.Equal(routing,restored);EsDailyBinaryAuditWriter.ValidateRouting(restored,scope);Assert.Throws<InvalidDataException>(()=>EsDailyBinaryAuditWriter.ValidateRouting(restored,scope with{SourceEpoch=Guid.NewGuid()}));Assert.Throws<InvalidDataException>(()=>EsDailyBinaryAuditWriter.ValidateRouting(restored with{Result=new(EsDailyRouteKind.None,"none","none")},scope));
 }
 [Fact]public void Missing_source_identity_error_is_recordable_without_fabricating_a_source_id()
 {
  var scope=new EsDailyBinaryAuditScope("RouterTests",Guid.NewGuid().ToString("D"),Guid.NewGuid());var route=new EsDailyRoutingObservation(Guid.NewGuid(),Guid.Empty,scope.Namespace,scope.EvaluationScopeId,scope.SourceEpoch.ToString("D"),null,null,"",new(EsDailyRouteKind.Error,"SOURCE_ID_MISSING","Strategy Error — Routing: source identity is missing."));EsDailyBinaryAuditWriter.ValidateRouting(route,scope);BacktestingResidentMultipartArchive.RequireBatch(new(1,[],[]){Routing=route,DecisionSequenceVersion=2},1);Assert.Throws<InvalidDataException>(()=>EsDailyBinaryAuditWriter.ValidateRouting(route with{Result=new(EsDailyRouteKind.BlockedNoTrade,"pending","No Trade.")},scope));
 }
 [Fact]public void Saved_projection_routing_row_does_not_mark_any_of_five_operators_as_evaluated()
 {
  var run=Run();var group=Group(run,EsDailyRouteKind.BlockedNoTrade);var routing=EsDailyRoutingObservation.Capture(group.GroupId,group.Trigger,group.Routing!);var fact=new BacktestingResidentSavedDisplayFact(group.GroupId.ToString("D"),"",group.GroupId.ToString("D"),"",group.Trigger.OriginalTriggerId,"ES20261218",null,null,null,[],[],null){Routing=routing};var page=Wire(BacktestingResidentSavedDisplayProjection.Display(Output(run,[])with{RuntimeView=null},[fact],0,1,new Dictionary<Guid,string>()));Assert.Equal("NoTrade",page.GetProperty("rows")[0].GetProperty("terminalState").GetString());Assert.Empty(page.GetProperty("snapshot").GetProperty("rows")[0].GetProperty("actors").EnumerateArray());
 }
}
