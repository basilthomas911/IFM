using Xunit;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
using Tool=Ifm.SnapshotRamQualificationRunner.Program;
public class ToolTests {
 static EsDailyRuntimeGroupResult Result(EsDailyStrategyRoutingResult? route=null) {
  var trigger=new EsDailySnapshotCaptureTrigger("ToolTests","scope",Guid.NewGuid(),"epoch",1,1,1);
  var group=new EsDailyRuntimeCaptureOwner().Capture(trigger,null,new EsDailyRuntimePreparedContext(Array.Empty<EsDailyRuntimePreparedBinding>()),null,null,null,routing:route);
  return new(group,[],1024);
 }
 [Theory][InlineData("Accepted")][InlineData("Rejected")][InlineData("Failed")][InlineData("Unknown")]
 public void PendingIsReplacedInOriginalSlotWithoutDuplicatingWorkflow(string phase) {
  var result=Result();var sink=new Tool.RuntimeResults();var pending=result with{FinancialHandoff=new("Pending",result.Group.GroupId)};
  sink.PublishRuntime(new(1,pending));var completed=result with{FinancialHandoff=new(phase,result.Group.GroupId,"actual response")};
  sink.PublishRuntime(new(1,completed));Assert.Single(sink.Batches);Assert.Same(completed,sink.Batches[0].Result);
  sink.PublishRuntime(new(2,Result()));Assert.Equal(2,sink.Batches.Count);
 }
 [Fact]public void ChangedDecisionReferenceCannotReplacePending(){var r=Result();var d=new EsDailyRuntimeDecision{Snapshot=r.Group.Snapshots[0],Operator=EsDailyOperator.RiskManagement,BusinessDecision=EsDailyBusinessDecision.RiskApproved,ReasonCode="RiskApproved",Explanation="Actual risk evidence"};r=r with{Decisions=[d]};var sink=new Tool.RuntimeResults();sink.PublishRuntime(new(1,r with{FinancialHandoff=new("Pending",r.Group.GroupId)}));Assert.Throws<InvalidDataException>(()=>sink.PublishRuntime(new(1,r with{Decisions=[d with{}],FinancialHandoff=new("Accepted",r.Group.GroupId)})));}
 [Fact]public void ChangedDeclaredBytesCannotReplacePending(){var r=Result();var sink=new Tool.RuntimeResults();sink.PublishRuntime(new(1,r with{FinancialHandoff=new("Pending",r.Group.GroupId)}));Assert.Throws<InvalidDataException>(()=>sink.PublishRuntime(new(1,r with{DeclaredBytes=2048,FinancialHandoff=new("Accepted",r.Group.GroupId)})));}
 [Fact]public void ForeignHandoffCannotBeStored(){var r=Result();Assert.Throws<InvalidDataException>(()=>new Tool.RuntimeResults().PublishRuntime(new(1,r with{FinancialHandoff=new("Pending",Guid.NewGuid())})));}
 [Fact]public void RepeatedPendingCannotReplacePending(){var r=Result();var b=new BacktestingResidentRuntimeBatch(1,r with{FinancialHandoff=new("Pending",r.Group.GroupId)});var sink=new Tool.RuntimeResults();sink.PublishRuntime(b);Assert.Throws<InvalidDataException>(()=>sink.PublishRuntime(b));}
 [Fact]public void ForeignGroupCannotReplacePending(){var r=Result();var sink=new Tool.RuntimeResults();sink.PublishRuntime(new(1,r with{FinancialHandoff=new("Pending",r.Group.GroupId)}));var foreign=Result();Assert.Throws<InvalidDataException>(()=>sink.PublishRuntime(new(1,foreign with{FinancialHandoff=new("Accepted",foreign.Group.GroupId)})));}
 [Fact]public void FinalCannotBeOverwrittenOrRepublished(){var r=Result();var sink=new Tool.RuntimeResults();sink.PublishRuntime(new(1,r with{FinancialHandoff=new("Accepted",r.Group.GroupId)}));Assert.Throws<InvalidDataException>(()=>sink.PublishRuntime(new(1,r with{FinancialHandoff=new("Rejected",r.Group.GroupId)})));}
 [Fact]public void InvalidSequenceAndMemoryRemainBounded(){var r=Result();var sink=new Tool.RuntimeResults();Assert.Throws<InvalidDataException>(()=>sink.PublishRuntime(new(2,r)));Assert.Throws<InvalidDataException>(()=>sink.PublishRuntime(new(1,r with{DeclaredBytes=67108865})));Assert.Empty(sink.Batches);}
 [Fact]public void ReplacementRetainsOneReservation(){var r=Result() with{DeclaredBytes=50000000};var sink=new Tool.RuntimeResults();sink.PublishRuntime(new(1,r with{FinancialHandoff=new("Pending",r.Group.GroupId)}));sink.PublishRuntime(new(1,r with{FinancialHandoff=new("Accepted",r.Group.GroupId)}));Assert.Single(sink.Batches);}
 [Theory][InlineData(EsDailyRouteKind.Error)][InlineData(EsDailyRouteKind.BlockedNoTrade)]
 public void ZeroSnapshotRoutingExplanationIsPreservedWithoutMaterializingFictionalDecisions(EsDailyRouteKind kind){var r=Result(new(kind,"ACTUAL_ROUTING_REASON","Actual routing evidence"));var wire=Tool.ExportRuntimeBatch(new(1,r));Assert.Empty(wire.Snapshots);Assert.Empty(wire.Decisions);Assert.NotNull(wire.Routing);Assert.Equal("ACTUAL_ROUTING_REASON",wire.Routing.Result.Code);Assert.Equal("Actual routing evidence",wire.Routing.Result.Description);}
}

