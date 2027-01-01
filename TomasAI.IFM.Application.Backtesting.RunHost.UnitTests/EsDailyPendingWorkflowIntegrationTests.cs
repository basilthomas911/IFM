using System.Collections.Concurrent;
using System.Collections.Immutable;
using NSubstitute;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Actual risk-approved C# evaluator/financial adapter, with one controlled asynchronous broker-response port.
/// No database, broker order or financial posting is performed by this component test.</summary>
public sealed class EsDailyPendingWorkflowIntegrationTests
{
 [Fact]
 public async Task Broker_wait_blocks_later_trigger_without_pipeline_or_queue_and_records_both_outcomes()
 {
  var facts=SnapshotSemanticFixture.Inputs();var first=facts.Single(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull);
  var bull=first.MorningBull.Value!;var history=bull.History.Value!;
  first=first with{SnapshotHash=null,MorningBull=first.MorningBull with{Value=bull with{History=bull.History with{Value=history with{Qualified=SnapshotAdapterFixture.P(new EsDailyFlag(true)),PriorSessions=SnapshotAdapterFixture.N(history.EligibleSessions.Value!.Items.Length,"sessions")}}}}};
  var cut=first.ObservationCut.Value!;long Int(EsDailyField<EsDailyNumber> f)=>long.Parse(f.Value!.ExactText!,System.Globalization.CultureInfo.InvariantCulture);
  var trigger=new EsDailySnapshotCaptureTrigger(first.Identity.Namespace,first.Identity.EvaluationScopeId,Guid.NewGuid(),cut.SourceEpoch.Value,Int(cut.SourceOrdinal),Int(cut.ExchangeEventNs),SnapshotAdapterFixture.At,SnapshotAdapterFixture.At,SnapshotAdapterFixture.At,InstrumentFacts:first.InstrumentSession,SignalCreatedNs:SnapshotAdapterFixture.At,OriginalCreatedOnNs:SnapshotAdapterFixture.At,GeneratedNs:SnapshotAdapterFixture.At,ClockDomain:"ControlledBrokerWait");
  var scope=trigger.EvaluationScopeId;var generation=Guid.NewGuid();var operation=Guid.NewGuid();
  var current=new EsDailyWaveFinancialInput{PositionState=EsDailyWavePositionState.Flat,AdmissionState=EsDailyStrategyAdmissionState.Normal,FinancialRevision=1,AdmissionRevision=1,TradingValueDate=DateOnly.Parse(first.InstrumentSession.Value!.ValueDate.Value!,System.Globalization.CultureInfo.InvariantCulture),ObservedNs=SnapshotAdapterFixture.At,RuntimeId=scope,OwnerGeneration=generation,Broker="Emulator",Account="Paper.Synthetic",Contract=first.InstrumentSession.Value!.Contract.Value,SignedQuantity=0};
  var authority=new EsDailySnapshotAuxiliaryPublication(trigger.Namespace,scope,current.Contract!,first.InstrumentSession.Value.ValueDate.Value!,"ControlledActualFinancialAuthority",SnapshotAdapterFixture.At,1,ImmutableDictionary<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget>.Empty.Add(EsDailyStrategyCode.MorningBull,new(){Extensions=ImmutableDictionary<string,EsDailyCanonicalValue>.Empty.Add(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,first.Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey])}));
  var input=new EsDailyTypedSnapshotInputs(new(trigger.SourceEpoch!,trigger.SourceOrdinal!.Value,SnapshotAdapterFixture.At,ImmutableDictionary<EsDailyStrategyCode,EsDailyStrategySnapshot>.Empty.Add(EsDailyStrategyCode.MorningBull,first)),[]){EnabledStrategies=EsDailyEnabledStrategies.MorningBull};
  var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var response=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var brokerCalls=0;var progress=new ConcurrentQueue<EsDailyRuntimeGroupResult>();var audit=new ConcurrentQueue<EsDailyRuntimeGroupResult>();
  var handoff=new EsDailyTypedAsyncHandoff(async (runtime,token)=>{Interlocked.Increment(ref brokerCalls);entered.TrySetResult();await response.Task.WaitAsync(token);},()=>null,CancellationToken.None,_=>{Volatile.Write(ref current,current with{PositionState=EsDailyWavePositionState.OpeningPending,AdmissionRevision=2,OpeningOperationId=operation,EsPendingOperationCount=1});return true;},group=>new("Accepted",group,"broker-ticket-1"));
  var binding=new EsDailyTypedFinancialBinding((_,_)=>throw new InvalidOperationException("No SQL authority read allowed."),Substitute.For<IEsDailySnapshotDecisionSink>(),_=>throw new InvalidOperationException("Audit cannot block submission."),Substitute.For<IEsDailySnapshotPostDecisionHandoff>(),_=>ValueTask.CompletedTask,CancellationToken.None,observeRuntime:r=>{audit.Enqueue(r);return true;},asyncHandoff:handoff,readCachedFinancialInput:_=>new(authority,Volatile.Read(ref current)));
  var session=new EsDailyTypedWorkflowSession(()=>SnapshotAdapterFixture.At);var adapter=new EsDailyTypedFinancialAdapter(session,SnapshotAdapterFixture.Limits,binding){SubmissionProgress=progress.Enqueue};
  Task<EsDailyTypedApplicationResult>? waiting=null;
  try
  {
   waiting=adapter.EvaluateAsync(trigger,input).AsTask();
   var readiness=await Task.WhenAny(entered.Task,waiting).WaitAsync(TimeSpan.FromSeconds(10));
   if(readiness==waiting){var early=await waiting;Assert.Fail("First workflow never reached broker wait: "+string.Join(" | ",early.Evaluation.Runtime.Decisions.Select(d=>d.ReasonCode+": "+d.Explanation)));}
   await entered.Task;Assert.False(waiting.IsCompleted);Assert.Equal(1,brokerCalls);Assert.Single(progress);Assert.Equal("Pending",progress.Single().FinancialHandoff!.Phase);
   Assert.Single(progress.Single().Group.Snapshots);Assert.Equal(5,progress.Single().Decisions.Length);Assert.Equal(EsDailyBusinessDecision.RiskApproved,progress.Single().Decisions[^1].BusinessDecision);
   var next=trigger with{OriginalTriggerId=Guid.NewGuid()};var blocked=await adapter.EvaluateAsync(next,input).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
   Assert.Equal(EsDailyRouteKind.BlockedNoTrade,blocked.Evaluation.Runtime.Group.Routing!.Kind);Assert.Empty(blocked.Evaluation.Runtime.Group.Snapshots);Assert.Empty(blocked.Evaluation.Runtime.Decisions);Assert.Equal(next.OriginalTriggerId,blocked.Evaluation.Runtime.Group.Trigger.OriginalTriggerId);Assert.Equal(1,brokerCalls);Assert.False(waiting.IsCompleted);
   Assert.Single(audit);Assert.Equal(EsDailyRouteKind.BlockedNoTrade,audit.Single().Group.Routing!.Kind);Assert.Equal(EsDailyTypedRecordingState.Pending,blocked.RecordingState);
   response.TrySetResult();var accepted=await waiting.WaitAsync(TimeSpan.FromSeconds(5));Assert.Equal("Accepted",accepted.FinancialHandoff!.Phase);Assert.Equal("broker-ticket-1",accepted.FinancialHandoff.Reason);Assert.Equal(1,brokerCalls);Assert.Equal(2,audit.Count);Assert.Equal(trigger.OriginalTriggerId,accepted.Evaluation.Runtime.Group.Trigger.OriginalTriggerId);
   Assert.Equal(1,audit.Count(r=>r.Decisions.Any(d=>d.BusinessDecision==EsDailyBusinessDecision.RiskApproved)));Assert.Equal(1,audit.Count(r=>r.Group.Routing!.Kind==EsDailyRouteKind.BlockedNoTrade));Assert.Equal(EsDailyWavePositionState.Flat,accepted.Evaluation.Runtime.Group.Snapshots.Single().Facts.WaveFinancialInput!.PositionState);Assert.Equal(EsDailyWavePositionState.OpeningPending,current.PositionState);
   // No blocked trigger is retained as executable work after acceptance; ticket is not a fill.
   await handoff.JoinAdmissionAsync(CancellationToken.None);Assert.Equal(1,brokerCalls);Assert.True(adapter.RequiresFinancialJoin);Assert.Equal(0,current.SignedQuantity);
  }
  finally{response.TrySetResult();if(waiting is not null)await waiting.WaitAsync(TimeSpan.FromSeconds(10));}
 }
}


