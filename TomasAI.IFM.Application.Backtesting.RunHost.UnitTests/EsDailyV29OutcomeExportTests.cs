using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using System.Collections.Concurrent;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Pure cold encoding/audit-envelope checks. No broker, database or financial execution.</summary>
public sealed class EsDailyV29OutcomeExportTests
{
 static readonly EsDailyCanonicalLimits Limits=new(128,1048576,100000);
 static EsDailyRuntimeGroupResult Group()
 {
  var view=new EsDailyWaveFinancialInput{PositionState=EsDailyWavePositionState.Flat,AdmissionState=EsDailyStrategyAdmissionState.Normal,FinancialRevision=7,AdmissionRevision=1,ObservedNs=1,SignedQuantity=0};
  return new EsDailyTypedWorkflowSession(()=>1).Evaluate(new("Tests",Guid.NewGuid().ToString("D"),Guid.NewGuid(),"epoch",1,1,1),new(null,[]){WaveFinancialInput=view}).Runtime;
 }
 [Fact]
 public void Cold_outcome_does_not_change_snapshot_hashes_or_operator_decisions()
 {
  var input=Group();var before=EsDailyRuntimeWireMaterializer.Materialize(input,Limits,new EsDailyRuntimePayloadMaterializer());
  var outcome=new EsDailyWaveHandoffOutcome("Rejected",input.Group.GroupId,"NoEligibleTrade");
  var annotated=input with{FinancialHandoff=outcome};var after=EsDailyRuntimeWireMaterializer.Materialize(annotated,Limits,new EsDailyRuntimePayloadMaterializer());
  Assert.Same(input.Group,annotated.Group);Assert.Same(outcome,after.FinancialHandoff);
  Assert.Equal(before.Snapshots.Select(s=>s.SnapshotHash),after.Snapshots.Select(s=>s.SnapshotHash));
  Assert.Equal(JsonSerializer.Serialize(before.Decisions,EsDailySnapshotJson.CreateOptions()),JsonSerializer.Serialize(after.Decisions,EsDailySnapshotJson.CreateOptions()));
  Assert.All(after.Snapshots,s=>Assert.Equal(EsDailyWavePositionState.Flat,s.WaveFinancialInput!.PositionState));
  Assert.True(annotated.ReservedBytes>input.ReservedBytes);
  var batch=new BacktestingResidentResultBatch(1,after.Snapshots,after.Decisions){FinancialHandoff=after.FinancialHandoff};
  var saved=JsonSerializer.Deserialize<BacktestingResidentResultBatch>(JsonSerializer.Serialize(batch,EsDailySnapshotJson.CreateOptions()),EsDailySnapshotJson.CreateOptions())!;
  Assert.Equal(outcome,saved.FinancialHandoff);Assert.Equal(7,saved.Snapshots[0].WaveFinancialInput!.FinancialRevision);
 }
 [Fact]
 public async Task Async_audit_stores_separate_handoff_metadata_without_rewriting_input_or_results()
 {
  var payloads=new ConcurrentQueue<JsonElement>();var finals=new ConcurrentQueue<JsonElement>();
  await using var audit=new EsDailyBoundedAuditSink((source,_)=>
  {
   if(source is EsDailyStrategyPipelineDecisionRecordedEvent){using var payload=source.ReadPayload(Limits);payloads.Enqueue(payload.RootElement.Clone());}
   if(source is EsDailyStrategyEvaluationFinalizedEvent){using var payload=source.ReadPayload(Limits);finals.Enqueue(payload.RootElement.Clone());}
   return Task.FromResult(new EsDailyAuditAppendReceipt(true,null,null,true,true));
  },new(100,128L*1048576,100,128L*1048576,20,TimeSpan.FromSeconds(10),TimeSpan.FromSeconds(1),TimeSpan.FromSeconds(15)),Limits);
  await audit.StartAsync();
  var owner=new EsDailyTypedAsyncHandoff((_,_)=>ValueTask.CompletedTask,()=>null,CancellationToken.None);
  var fixture=new EsDailyV29WaveFinancialInputTests.Fixture(owner);
  var actual=await fixture.Evaluate();await owner.JoinAdmissionAsync(CancellationToken.None);
  Assert.Equal("Pending",actual.FinancialHandoff?.Phase);
  var group=actual.Evaluation.Runtime;
  Assert.True(audit.TryRecordRuntime(group));await audit.DrainAsync();
  Assert.Equal(0,audit.Status.Dropped);Assert.Equal(20,payloads.Count);
  Assert.Equal(4,finals.Count);Assert.Single(finals,p=>p.GetProperty("aggregate").GetProperty("handoffDisposition").GetString()=="Pending");
  var risk=payloads.Where(p=>p.TryGetProperty("financialHandoff",out _)).ToArray();Assert.Single(risk);
  Assert.All(risk,p=>
  {
   Assert.Equal("Pending",p.GetProperty("financialHandoff").GetProperty("phase").GetString());
   var captured=p.GetProperty("snapshot").Deserialize<EsDailyStrategySnapshot>(EsDailySnapshotJson.CreateOptions())!;
   Assert.Equal(EsDailyWavePositionState.Flat,captured.WaveFinancialInput!.PositionState);
   Assert.False(p.GetProperty("result").TryGetProperty("financialHandoff",out _));
  });
 }
}
