using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;
public sealed class EsDailyRoutedBinaryAuditTests
{
 static EsDailyRuntimeGroupResult Runtime(EsDailyRouteKind kind,string scope,string epoch)
 {
  var trigger=new EsDailySnapshotCaptureTrigger("RouterAudit",scope,Guid.NewGuid(),epoch,1,1,1,GeneratedNs:1);
  var group=new EsDailyRuntimeCaptureOwner().Capture(trigger,null,new EsDailyRuntimePreparedContext(Array.Empty<EsDailyStrategySnapshot>()),null,null,null,routing:new(kind,"ROUTING.TEST","Exact router result.",kind==EsDailyRouteKind.Selected?EsDailyStrategyCode.MorningBull:null));
  ImmutableArray<EsDailyRuntimeDecision> decisions=group.Snapshots.IsEmpty?[]:[new(){Snapshot=group.Snapshots[0],Operator=EsDailyOperator.RegimeDiscovery,BusinessDecision=EsDailyBusinessDecision.NotEligible,ReasonCode="REGIME.UNIT",Explanation="Actual regime comparison rejected."}];return new(group,decisions,4096);
 }
 [Fact]public async Task Error_and_blocked_rows_commit_two_routing_events_with_zero_fake_snapshots_or_operator_decisions()
 {
  var scope=Guid.NewGuid().ToString("D");var epoch=Guid.NewGuid().ToString("D");var actual=new List<EsDailyBinaryAuditEvaluation>();await using var sink=new EsDailyBoundedAuditSink((_,_)=>throw new InvalidOperationException("Legacy JSON forbidden"),new(100,128L*1048576,100,8L*1048576,20,TimeSpan.FromSeconds(10),TimeSpan.FromSeconds(1),TimeSpan.FromSeconds(15)),new(128,1048576,100000));
  sink.BindBinaryRuntimeAppend((rows,_)=>{actual.AddRange(rows);Assert.All(rows,r=>{Assert.Null(r.Snapshot);Assert.Empty(r.Decisions);Assert.True(r.Routing!.IsVisibleException);Assert.Equal(scope,EsDailyBinaryAuditWriter.ScopeOf(r).EvaluationScopeId);});return Task.FromResult(new EsDailyBinaryAuditAppendReceipt(true,0,0,0,rows.Count,100,1,1){RoutingRecords=rows.Count});});await sink.StartAsync();Assert.True(sink.TryRecordRuntime(Runtime(EsDailyRouteKind.Error,scope,epoch)));Assert.True(sink.TryRecordRuntime(Runtime(EsDailyRouteKind.BlockedNoTrade,scope,epoch)));await sink.DrainAsync();Assert.Equal(2,actual.Count);Assert.Equal(2,sink.Status.Committed);Assert.Equal(0,sink.Status.Finalized);Assert.Equal(0,sink.Status.Dropped);Assert.Equal(0,sink.Status.AppendUnconfirmed);
 }
 [Fact]public async Task None_is_not_enqueued_as_strategy_or_routing_decision()
 {
  var calls=0;await using var sink=new EsDailyBoundedAuditSink((_,_)=>throw new InvalidOperationException("Legacy JSON forbidden"),new(100,128L*1048576,100,8L*1048576,20,TimeSpan.FromSeconds(10),TimeSpan.FromSeconds(1),TimeSpan.FromSeconds(15)),new(128,1048576,100000));sink.BindBinaryRuntimeAppend((_,_)=>{calls++;throw new InvalidOperationException("None must not reach writer");});await sink.StartAsync();Assert.True(sink.TryRecordRuntime(Runtime(EsDailyRouteKind.None,Guid.NewGuid().ToString("D"),Guid.NewGuid().ToString("D"))));await sink.DrainAsync();Assert.Equal(0,calls);Assert.Equal(0,sink.Status.Committed);Assert.Equal(0,sink.Status.Dropped);
 }
 [Fact]public void Selected_capture_has_one_real_snapshot_and_exact_actual_prefix_with_routing_evidence()
 {
  var runtime=Runtime(EsDailyRouteKind.Selected,Guid.NewGuid().ToString("D"),Guid.NewGuid().ToString("D"));var rows=EsDailyRuntimeBinaryAuditEvidence.Capture(runtime);Assert.Single(rows);Assert.NotNull(rows[0].Snapshot);Assert.Single(rows[0].Decisions);Assert.Equal(runtime.Decisions[0].Explanation,rows[0].Decisions[0].Explanation);Assert.True(rows[0].Snapshot!.Extensions.ContainsKey("ES.Daily.StrategyRouting.v1"));
 }
}
