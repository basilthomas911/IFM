using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
public sealed class PaperSnapshotDispatchTests
{
 static EsDailySnapshotRiskInputEnvelope Input()=>new("ControlledTechnicalForwardingOnly",Guid.NewGuid(),"Opaque.Evaluation",null!,[]);
 static EsDailySessionEntityId Session()=>new(Guid.NewGuid(),new(2026,11,4),"ES20261218","Controlled_TechnicalRoutingOnly");
 static EsDailyPaperOwner ColdPaper()=>new(null!,null!,null!,null!,null!,null!,null!,null!,null!,new(),new(),null!,null!,TimeProvider.System,null!);
 [Fact]public async Task Actual_unstarted_paper_owner_rejects_without_resolving_a_broker_or_publishing_financial_work()
 {using var actual=ColdPaper();var result=await actual.SubmitSnapshotOpeningAsync(Input(),default);Assert.Equal("Rejected",result.Outcome);Assert.Equal("SessionNotReady",result.Category);Assert.False(actual.Ready);}
 [Fact]public async Task Actual_disposed_paper_owner_permanently_rejects_new_snapshot_dispatch()
 {var actual=ColdPaper();actual.Dispose();var result=await actual.SubmitSnapshotOpeningAsync(Input(),default);Assert.Equal("Rejected",result.Outcome);Assert.Equal("PaperOwnerDisposed",result.Category);}
 [Fact]public async Task Forwarding_preserves_exact_input_token_reply_and_the_one_original_pending_task()
 {
  var input=Input();var reply=new EsDailySubmissionResult(Guid.NewGuid(),Guid.NewGuid(),"ControlledReplyOnly","NoFinancialAction");var calls=0;using var cancel=new CancellationTokenSource();var pending=new TaskCompletionSource<EsDailySubmissionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
  var forwarded=EsDailySnapshotSubmissionForwarder.Forward(input,cancel.Token,false,true,Session(),(received,token)=>{calls++;Assert.Same(input,received);Assert.Equal(cancel.Token,token);return new(pending.Task);});
  Assert.False(forwarded.IsCompleted);pending.SetResult(reply);Assert.Same(reply,await forwarded);Assert.Equal(1,calls);
 }
 [Fact]public async Task A_protection_source_from_another_session_never_reaches_the_current_session_delegate()
 {
  var current=Session();var signal=new EsDailyCommittedExitFrame(Session(),Guid.NewGuid(),new(1,1000,6000m,1,false,1,false,-1),Guid.NewGuid(),1);
  var input=Input() with{Protection=new("Opaque.Evaluation",new('a',64),"ControlledClock",signal,1,1,Guid.NewGuid(),Guid.NewGuid())};var calls=0;
  var result=await EsDailySnapshotSubmissionForwarder.Forward(input,default,false,true,current,(_,_)=>{calls++;throw new Exception("Must not dispatch");});Assert.Equal("SnapshotSourceSessionMismatch",result.Category);Assert.Equal(0,calls);
 }
 [Theory][InlineData(false,true)][InlineData(true,false)]public async Task Missing_session_or_target_never_creates_a_financial_request(bool hasSession,bool hasTarget)
 {
  var calls=0;Func<EsDailySnapshotRiskInputEnvelope,CancellationToken,ValueTask<EsDailySubmissionResult>>? target=hasTarget?(_,_)=>{calls++;throw new Exception("Must not dispatch");}:null;
  var result=await EsDailySnapshotSubmissionForwarder.Forward(Input(),default,false,true,hasSession?Session():null,target);Assert.Equal("SessionNotReady",result.Category);Assert.Equal(0,calls);
 }
 [Fact]public void Cancellation_is_preserved_before_dispatch()
 {using var cancel=new CancellationTokenSource();cancel.Cancel();var calls=0;Assert.Throws<OperationCanceledException>(()=>EsDailySnapshotSubmissionForwarder.Forward(Input(),cancel.Token,false,true,Session(),(_,_)=>{calls++;throw new Exception("Must not dispatch");}));Assert.Equal(0,calls);}
}
