using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using Xunit;
namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class EsDailyRouterSubmissionWaitTests
{
 static readonly DateTime Now=new(2026,12,14,15,0,0,DateTimeKind.Utc);
 static EsDailyRuntimeGroupResult Group()=>new EsDailyTypedWorkflowSession(()=>1).Evaluate(
  new EsDailySnapshotCaptureTrigger("Tests",Guid.NewGuid().ToString("D"),Guid.NewGuid(),"epoch",1,1,1),new(null,[])).Runtime;
 static BrokerSubmissionContext Context()=>new(Guid.NewGuid(),"workflow","iti-42","Emulator",BrokerEnvironment.Emulator,"paper",Guid.NewGuid(),7,Guid.NewGuid(),"ES20270319",2,Now,Guid.NewGuid());

 [Fact] public async Task DelayedBrokerAcceptanceKeepsOriginalWorkflowInProgressAndRejectsEveryOtherTrigger()
 {
  var runtime=Group();var context=Context();var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  var response=new TaskCompletionSource<BrokerAcknowledgedSubmissionReceipt>(TaskCreationOptions.RunContinuationsAsynchronously);
  IBrokerSubmissionNotification? notification=null;var calls=0;var sourceTicks=0;string? financialBlock=null;
  var owner=new EsDailyTypedAsyncHandoff(async(_,_)=>{
   Interlocked.Increment(ref calls);entered.SetResult();var actual=await response.Task;
   notification=BrokerSubmissionOutcomeNotifications.FromAcknowledged(context,actual,"actual-broker-ticket");financialBlock="PositionAlreadyOpen";
  },()=>financialBlock,CancellationToken.None,_=>true,id=>new(BrokerSubmissionOutcomeNotifications.WorkflowPhase(notification!),id));
  Assert.Equal("Pending",owner.TrySubmit(runtime,CancellationToken.None).Phase);
  await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
  var originalWorkflow=owner.JoinAdmissionAsync(CancellationToken.None);
  Assert.False(originalWorkflow.IsCompleted);Assert.True(owner.IsPending);Assert.Null(notification);
  for(var i=0;i<100;i++){
   sourceTicks++;var blocked=owner.TrySubmit(Group(),CancellationToken.None);
   Assert.Equal("Rejected",blocked.Phase);Assert.Equal("TradeSubmissionPending",blocked.Reason);
  }
  Assert.Equal(100,sourceTicks);Assert.Equal(1,calls);Assert.False(originalWorkflow.IsCompleted);
  response.SetResult(new(true,context.OperationId,"broker-ticket",7,"Accepted",Now.AddSeconds(1)));
  await originalWorkflow.WaitAsync(TimeSpan.FromSeconds(5));
  Assert.Equal("Accepted",owner.State.Phase);Assert.Equal(runtime.Group.GroupId,owner.State.GroupId);
  Assert.IsType<OrderSubmissionAcceptedEvent>(notification);Assert.False(owner.IsPending);
  Assert.Equal("PositionAlreadyOpen",owner.TrySubmit(Group(),CancellationToken.None).Reason);Assert.Equal(1,calls);
 }

 [Theory] [InlineData("Refused","Rejected",BrokerSubmissionFailureCertainty.DefiniteRejected)]
 [InlineData("Rejected","Failed",BrokerSubmissionFailureCertainty.DefiniteNotSubmitted)]
 [InlineData("Unresolved","Unknown",BrokerSubmissionFailureCertainty.OutcomeUnknown)]
 public async Task ActualResponseCertaintyDeterminesCompletionWithoutInventingOrderSubmitted(string outcome,string phase,BrokerSubmissionFailureCertainty certainty)
 {
  var runtime=Group();var context=Context();IBrokerSubmissionNotification? notification=null;
  var response=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  var owner=new EsDailyTypedAsyncHandoff(async(_,_)=>{
   await response.Task;notification=BrokerSubmissionOutcomeNotifications.FromOwnerOutcome(context,outcome,"broker-reason",null,"owner-receipt",Now);
  },()=>null,CancellationToken.None,_=>true,id=>new(BrokerSubmissionOutcomeNotifications.WorkflowPhase(notification!),id));
  Assert.Equal("Pending",owner.TrySubmit(runtime,CancellationToken.None).Phase);
  var waiting=owner.JoinAdmissionAsync(CancellationToken.None);Assert.False(waiting.IsCompleted);
  response.SetResult();await waiting.WaitAsync(TimeSpan.FromSeconds(5));
  var failed=Assert.IsType<OrderSubmissionFailedEvent>(notification);Assert.Equal(certainty,failed.Certainty);
  Assert.Equal(phase,owner.State.Phase);Assert.Equal(context,failed.Context);
  if(phase=="Unknown")Assert.Equal("FinancialOutcomeUnknown",owner.TrySubmit(Group(),CancellationToken.None).Reason);
 }

 [Fact] public async Task CancellingUiDoesNotCancelMaterialOwnerOrPermitDuplicateOrder()
 {
  using var ui=new CancellationTokenSource();var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var calls=0;
  var owner=new EsDailyTypedAsyncHandoff(async(_,materialToken)=>{Interlocked.Increment(ref calls);await release.Task;Assert.False(materialToken.IsCancellationRequested);},
   ()=>null,CancellationToken.None,_=>true,id=>new("Accepted",id));
  owner.TrySubmit(Group(),ui.Token);ui.Cancel();Assert.True(owner.IsPending);
  Assert.Equal("TradeSubmissionPending",owner.TrySubmit(Group(),CancellationToken.None).Reason);
  release.SetResult();await owner.JoinAdmissionAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));Assert.Equal(1,calls);
 }

 [Fact] public async Task PendingMaterialOperationCannotBeReportedAsAdmissionCompletedWhenActualResponseIsUnknown()
 {
  var owner=new EsDailyTypedAsyncHandoff((_,_)=>ValueTask.CompletedTask,()=>null,CancellationToken.None,_=>true,id=>new("Unknown",id,"MissingBrokerResponse"));
  owner.TrySubmit(Group(),CancellationToken.None);await owner.JoinAdmissionAsync(CancellationToken.None);
  Assert.Equal("Unknown",owner.State.Phase);Assert.Equal("FinancialOutcomeUnknown",owner.TrySubmit(Group(),CancellationToken.None).Reason);
 }
 [Fact] public async Task PhysicalResponseDeadlineReturnsUnknownWithoutCancellingOrRetryingActualBrokerTask()
 {
  var material=new TaskCompletionSource<TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor.EsDailySubmissionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
  var calls=1;var timeouts=0;
  var timeout=await EsDailyBrokerResponseWait.WaitAsync(material.Task,TimeSpan.FromMilliseconds(20),()=>{
   timeouts++;return new(Guid.Empty,Guid.Empty,"Unresolved","ConfiguredDeadline");});
  Assert.Equal("Unresolved",timeout.Outcome);Assert.Equal(1,timeouts);Assert.Equal(1,calls);
  Assert.False(material.Task.IsCompleted);Assert.False(material.Task.IsCanceled);
  var actual=new TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor.EsDailySubmissionResult(Guid.NewGuid(),Guid.NewGuid(),"Accepted","BrokerAck","ticket");
  material.SetResult(actual);Assert.Same(actual,await material.Task);Assert.Equal(1,calls);
 }
 [Fact] public async Task LateAcceptanceAppendsFinancialEvidenceButDoesNotRewriteCompletedWorkflowTimeout()
 {
  var context=Context();var material=new TaskCompletionSource<TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor.EsDailySubmissionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
  IBrokerSubmissionNotification? latest=null;var calls=0;
  var owner=new EsDailyTypedAsyncHandoff(async(_,_)=>{
   Interlocked.Increment(ref calls);
   var outcome=await EsDailyBrokerResponseWait.WaitAsync(material.Task,TimeSpan.FromMilliseconds(20),()=>new(Guid.Empty,context.OperationId,"Unresolved","ConfiguredDeadline"));
   latest=BrokerSubmissionOutcomeNotifications.FromOwnerOutcome(context,outcome.Outcome,outcome.Category,outcome.BrokerOrderId,"owner",Now);
  },()=>null,CancellationToken.None,_=>true,id=>new(BrokerSubmissionOutcomeNotifications.WorkflowPhase(latest!),id));
  owner.TrySubmit(Group(),CancellationToken.None);await owner.JoinAdmissionAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
  Assert.Equal("Unknown",owner.State.Phase);Assert.False(material.Task.IsCompleted);
  var completedWorkflow=owner.State;
  material.SetResult(new(Guid.NewGuid(),context.OperationId,"Accepted","BrokerAck","late-ticket"));
  var actual=await material.Task;
  var accepted=BrokerSubmissionOutcomeNotifications.FromOwnerOutcome(context,actual.Outcome,actual.Category,actual.BrokerOrderId,"late-owner",Now.AddSeconds(1));
  Assert.True(BrokerSubmissionOutcomeNotifications.CanAdvance(latest,accepted));latest=accepted;
  Assert.Same(completedWorkflow,owner.State);Assert.Equal("Unknown",owner.State.Phase);Assert.Equal(1,calls);
  Assert.Equal("FinancialOutcomeUnknown",owner.TrySubmit(Group(),CancellationToken.None).Reason);
 }
 [Fact] public async Task AlreadyAcknowledgedResponseNeedsNoDelayAndCannotCallTimeoutHandler()
 {
  var actual=new TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor.EsDailySubmissionResult(Guid.NewGuid(),Guid.NewGuid(),"Accepted","BrokerAck","ticket");
  var result=await EsDailyBrokerResponseWait.WaitAsync(Task.FromResult(actual),TimeSpan.FromSeconds(1),()=>throw new InvalidOperationException("No timeout expected"));
  Assert.Same(actual,result);
 }

}
