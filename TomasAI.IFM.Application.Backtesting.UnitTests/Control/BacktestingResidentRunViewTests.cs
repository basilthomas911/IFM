using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed partial class BacktestingResidentRunViewTests
{
 static readonly DateOnly Day=new(2026,11,4);
 static BacktestingStartInput Input()=>new(Guid.NewGuid(),Day,Day,50000,new('a',64),new('b',64));
 static BacktestingResidentPreparedBinding Binding(long maximum=16777216)=>new(Guid.NewGuid(),1,new("Controlled result-bound unit fixture",new('a',64),new('b',64),Day,Day),["MorningBull"],256,maximum);
 static TaskCompletionSource<T> Signal<T>()=>new(TaskCreationOptions.RunContinuationsAsynchronously);
 sealed class Runner(Func<BacktestingResidentRunContext,CancellationToken,Task<BacktestingResidentRunResult>> run):IBacktestingResidentRunner
 {public Task<BacktestingResidentRunResult> RunAsync(BacktestingResidentRunContext c,CancellationToken t)=>run(c,t);}
 static BacktestingResidentRunResult Summary()=>new(BacktestingResidentOutcome.NoTrade,"Controlled unit fixture only",JsonSerializer.SerializeToElement(new{scope="UnitOnly"}));
 static BacktestingResidentResultBatch Batch(long sequence,BacktestingResidentRunContext run)
 {
  var id=new EsDailyIdentity(new("EsDailyStrategySnapshot"),run.RunId.ToString("N"),run.RunId.ToString("N"),Guid.NewGuid(),"eval/"+sequence,"snapshot/"+sequence,"group/"+sequence,EsDailyStrategyCode.MorningBull,"Daily","UnitOnly");
  var snapshot=new EsDailyStrategySnapshot{Identity=id,SnapshotHash=new('c',64)};
  var decisions=Enum.GetValues<EsDailyOperator>().Select(op=>new EsDailyOperatorResult{DecisionId=id.SnapshotId+"/"+op,Identity=id,SnapshotHash=snapshot.SnapshotHash,Operator=op,ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=EsDailyBusinessDecision.NotEligible,EvaluatorVersion="UnitOnly",ReasonCode="UNIT_ONLY",Explanation="Controlled memory-bound test, not strategy qualification."}).ToImmutableArray();
  return new(sequence,[snapshot],decisions);
 }
 [Fact]public async Task Active_view_is_current_and_old_sink_cannot_publish_into_fresh_run()
 {
  await using var s=new BacktestingResidentSession(TimeProvider.System);var entered=Signal<bool>();var release=Signal<bool>();IBacktestingResidentResultSink? old=null;var calls=0;
  s.Bind(Binding(),new Runner(async(c,t)=>{if(++calls==1){old=c.Results;c.Results!.Publish(Batch(1,c));}else{entered.SetResult(true);await release.Task.WaitAsync(t);}return Summary();}));
  try{
  var first=s.Start(Input());await s.Completion;var previous=s.Output(first.RunId);Assert.Single(previous.View!.Batches);Assert.Equal(first.RunId,previous.View.RunId);
  var second=s.Start(Input());try{await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));var current=s.Output(second.RunId);Assert.Equal(second.RunId,current.View!.RunId);Assert.NotEqual(previous.View.SourceEpoch,current.View.SourceEpoch);Assert.Empty(current.View.Batches);Assert.Throws<InvalidOperationException>(()=>old!.Publish(previous.View.Batches[0]));Assert.Empty(s.Output(second.RunId).View!.Batches);}finally{release.TrySetResult(true);}await s.Completion;
  }finally{release.TrySetResult(true);using var join=new CancellationTokenSource(TimeSpan.FromSeconds(5));await s.StopAndJoinAsync(join.Token);}
 }
 [Fact]public async Task Accumulation_limit_stops_before_retaining_rejected_batch_and_preserves_technical_partial()
 {
  var probe=new BacktestingResidentRunContext(Guid.NewGuid(),1,Guid.NewGuid(),1,["MorningBull"],Input());var one=JsonSerializer.SerializeToUtf8Bytes(Batch(1,probe),EsDailySnapshotJson.CreateOptions()).Length;
  await using var s=new BacktestingResidentSession(TimeProvider.System);s.Bind(Binding(one+512),new Runner((c,t)=>{c.Results!.Publish(Batch(1,c));c.Results.Publish(Batch(2,c));return Task.FromResult(Summary());}));
  var run=s.Start(Input());await s.Completion;var output=s.Output(run.RunId);Assert.Equal("Failed",output.ExecutionOutcome);Assert.Equal("BACKTEST.RESIDENT.RESULT_BYTE_LIMIT",output.Run.Detail);Assert.Single(output.View!.Batches);Assert.InRange(output.View.Bytes,1,one+512);Assert.Equal(BacktestingResidentOutcome.Error,output.Result!.Outcome);Assert.True(output.Result.IsPartial);
 }
}
