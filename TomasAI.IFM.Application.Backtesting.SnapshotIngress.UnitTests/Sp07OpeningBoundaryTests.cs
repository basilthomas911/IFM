using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class Sp07OpeningBoundaryTests
{
 static (EsDailyStrategySnapshot Snapshot,ImmutableArray<EsDailyOperatorResult> Results) Inputs()=>SnapshotSingleActorCompatibilityTests.Inputs(EsDailyStrategyCode.MorningBull);
 sealed class Prepared:IEsDailySnapshotOpeningPreparation
 {
  public EsDailySnapshotRiskInputEnvelope Request;
  public Prepared(EsDailyStrategySnapshot s,ImmutableArray<EsDailyOperatorResult> r){Request=new(EsDailySnapshotRiskInputCodec.Version,Guid.NewGuid(),s.Identity.EvaluationId,s,r);}
  public bool TryPrepare(EsDailyStrategySnapshot s,ImmutableArray<EsDailyOperatorResult> r,out EsDailySnapshotRiskInputEnvelope? request,out string reason){request=Request;reason="ControlledBoundary";return true;}
 }
 [Fact]public async Task PureCollectorNeedsNoGrantAndRecordsActualIntentWithoutOwnerReceipt()
 {
  var(s,r)=Inputs();var records=new List<EsDailySnapshotOpeningReceipt>();
  var collector=new EsDailySnapshotOpeningHandoff(new EsDailySnapshotOpeningPreparation(),new("SnapshotDecision",true,false),1,2*1024*1024,records.Add);
  await collector.DispatchAsync(s,r,default);var receipt=Assert.Single(records);Assert.Null(receipt.OwnerReceipt);Assert.Equal("NotDispatchedByProfile",receipt.Disposition);
  var envelope=EsDailySnapshotRiskInputCodec.Decode(receipt.PreparedRequest.ToArray());Assert.Equal(s.Identity.EvaluationId,envelope.EvaluationId);Assert.Equal(s.SnapshotHash,envelope.Snapshot.SnapshotHash);Assert.Equal(5,envelope.ActualResults.Length);
  Assert.Equal(receipt.RequestHash,Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(receipt.PreparedRequest.AsSpan())));
 }
 [Fact]public async Task DuplicateConflictAndCapacityCannotReplaceCollectedIntent()
 {
  var(s,r)=Inputs();var p=new Prepared(s,r);var records=new List<EsDailySnapshotOpeningReceipt>();var b=new EsDailySnapshotOpeningHandoff(p,new("SnapshotDecision",true,false),1,2*1024*1024,records.Add);
  await b.DispatchAsync(s,r,default);await b.DispatchAsync(s,r,default);Assert.Single(records);
  p.Request=p.Request with{TechnicalDecisionId=Guid.NewGuid()};await Assert.ThrowsAsync<InvalidDataException>(async()=>await b.DispatchAsync(s,r,default));Assert.Single(b.Collected);
 }
 [Fact]public async Task ByteBudgetCancellationAndWrongEvaluationPreventDispatch()
 {
  var(s,r)=Inputs();var p=new Prepared(s,r);var b=new EsDailySnapshotOpeningHandoff(p,new("SnapshotDecision",true,false),1,1,_=>{});
  await Assert.ThrowsAsync<InvalidOperationException>(async()=>await b.DispatchAsync(s,r,default));Assert.Empty(b.Collected);
  using var c=new CancellationTokenSource();c.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(async()=>await b.DispatchAsync(s,r,c.Token));
  p.Request=p.Request with{EvaluationId="wrong"};await Assert.ThrowsAsync<InvalidDataException>(async()=>await b.DispatchAsync(s,r,default));Assert.Empty(b.Collected);
 }
 [Fact]public async Task FinancialCapabilityIsExplicitAndUnknownOutcomeIsNeverRetried()
 {
  var(s,r)=Inputs();var p=new Prepared(s,r);var calls=0;ValueTask<EsDailySubmissionResult> Execute(EsDailySnapshotRiskInputEnvelope input,CancellationToken token){calls++;return ValueTask.FromResult(new EsDailySubmissionResult(Guid.NewGuid(),input.TechnicalDecisionId,"Unknown","ControlledBoundaryOnly"));}
  Assert.Throws<ArgumentException>(()=>new EsDailySnapshotOpeningHandoff(p,new("SnapshotDecision",true,false),1,1024,_=>{},Execute));
  Assert.Throws<ArgumentException>(()=>new EsDailySnapshotOpeningHandoff(p,new("ApplicationLifecycle",true,true),1,1024,_=>{}));
  var receipts=new List<EsDailySnapshotOpeningReceipt>();var b=new EsDailySnapshotOpeningHandoff(p,new("ApplicationLifecycle",true,true),1,2*1024*1024,receipts.Add,Execute,new ControlledProtectionFixture());
  await Assert.ThrowsAsync<InvalidDataException>(async()=>await b.DispatchAsync(s,r.RemoveAt(0),default));Assert.Equal(0,calls);
  await b.DispatchAsync(s,r,default);Assert.Equal(1,calls);Assert.Equal("Unknown",Assert.Single(receipts).OwnerReceipt!.Outcome);Assert.Empty(b.Collected);
 }
 [Fact]public async Task InFlightOwnerCallCannotCreateMorePreparationBuffersOrWaitQueue()
 {
  var(s,r)=Inputs();var p=new Prepared(s,r);var done=new TaskCompletionSource<EsDailySubmissionResult>(TaskCreationOptions.RunContinuationsAsynchronously);var calls=0;
  ValueTask<EsDailySubmissionResult> Execute(EsDailySnapshotRiskInputEnvelope request,CancellationToken token){calls++;return new(done.Task);}
  var b=new EsDailySnapshotOpeningHandoff(p,new("ApplicationLifecycle",true,true),1,2*1024*1024,_=>{},Execute,new ControlledProtectionFixture());var first=b.DispatchAsync(s,r,default).AsTask();
  try{await Assert.ThrowsAsync<InvalidOperationException>(async()=>await b.DispatchAsync(s,r,default));Assert.Equal(1,calls);}
  finally{done.TrySetResult(new(Guid.NewGuid(),p.Request.TechnicalDecisionId,"Unknown","ControlledBoundaryOnly"));await first.WaitAsync(TimeSpan.FromSeconds(5));}
 }
}
