using System.Collections.Immutable;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
using static TomasAI.IFM.Application.Backtesting.RunHost.UnitTests.EsDailyStrategyRouterAdapterTests;
namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class EsDailyTypedLiveIngressTests
{
 sealed class MutableClock:TimeProvider{public DateTimeOffset Now=DateTimeOffset.Parse("2026-11-09T09:30:00-05:00",global::System.Globalization.CultureInfo.InvariantCulture);public override DateTimeOffset GetUtcNow()=>Now;}
 sealed class CallbackSource(EsDailySnapshotSourceView? view,Action callback):IEsDailySnapshotSourceViewReader{public EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger trigger){callback();return view;}}
 sealed class FrozenClock:TimeProvider{public override DateTimeOffset GetUtcNow()=>DateTimeOffset.Parse("2026-11-09T09:30:00-05:00",global::System.Globalization.CultureInfo.InvariantCulture);}
 sealed class Source(EsDailySnapshotSourceView? view):IEsDailySnapshotSourceViewReader{public int Reads;public EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger trigger){Reads++;return view;}}
 sealed class Provider(EsDailyTypedLiveRuntime? runtime):IEsDailyTypedLiveRuntimeProvider{public EsDailyTypedLiveRuntime? Read(EsDailySnapshotCaptureTrigger trigger)=>runtime;}
 static EsDailyTypedLiveRuntime Runtime(EsDailySnapshotCaptureTrigger t)
 {
  var authority=new EsDailySnapshotAuxiliaryPublication(t.Namespace,t.EvaluationScopeId,"ES20261218","2026-11-09","ControlledFinancialOwner",t.EventNs!.Value,0,ImmutableDictionary<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget>.Empty);
  var owner=new EsDailyTypedAsyncHandoff((_,_)=>throw new InvalidOperationException("No entry is expected for this market-unavailable component case."),()=>null,CancellationToken.None);
  var binding=new EsDailyTypedFinancialBinding((_,_)=>throw new InvalidOperationException("No SQL allowed."),Substitute.For<IEsDailySnapshotDecisionSink>(),_=>throw new InvalidOperationException("No audit drain allowed."),Substitute.For<IEsDailySnapshotPostDecisionHandoff>(),_=>ValueTask.CompletedTask,CancellationToken.None,observeRuntime:_=>true,asyncHandoff:owner,readCachedFinancialInput:_=>new(authority,Financial()));
  return new(new EsDailyTypedWorkflowSession(()=>t.EventNs.Value),binding,new(128,4*1024*1024,100000),"Controlled.IntegrationProofOnly");
 }
 static EsDailySnapshotSourceView SingleBullSource(EsDailySnapshotCaptureTrigger t)
 {
  var source=Inputs(t,EsDailyStrategyCode.MorningBull,EsDailyStrategyCode.MorningBear).Source!;
  var bear=source.Targets[EsDailyStrategyCode.MorningBear];
  bear=bear with{Configuration=EsDailyField<EsDailyResolvedConfiguration>.Present(bear.Configuration.Value! with{Enabled=EsDailyField<EsDailyFlag>.Present(new(false))})};
  return source with{Targets=source.Targets.SetItem(EsDailyStrategyCode.MorningBear,bear)};
 }
 [Fact] public void Nonfinancial_runtime_is_explicit_and_financial_constructor_stays_strict()
 {
  var t=Trigger();var session=new EsDailyTypedWorkflowSession(()=>t.EventNs!.Value);var limits=new EsDailyCanonicalLimits(128,4*1024*1024,100000);
  var runtime=EsDailyTypedLiveRuntime.CreateNonfinancial(session,limits,"IN04.ExplicitNonfinancial");
  Assert.Same(session,runtime.Session);Assert.Null(runtime.Financial);Assert.False(runtime.FinancialExecutionEnabled);Assert.False(runtime.Adapter.FinancialExecutionEnabled);Assert.False(runtime.Adapter.RequiresFinancialJoin);
  Assert.Throws<ArgumentNullException>(()=>new EsDailyTypedLiveRuntime(session,null!,limits,"MustNotFallback"));
  Assert.Throws<ArgumentException>(()=>EsDailyTypedLiveRuntime.CreateNonfinancial(session,limits,""));
 }
 [Theory][InlineData(EsDailyDeliveryKind.LiveCompletion)][InlineData(EsDailyDeliveryKind.LivePriceObservation)]
 public async Task Explicit_nonfinancial_live_role_uses_same_typed_workflow_without_financial_owner(EsDailyDeliveryKind kind)
 {
  var t=Trigger();var source=new Source(SingleBullSource(t));var memory=new EsDailyTypedLiveOutcomeMemory();var observed=new TaskCompletionSource<EsDailyTypedLiveOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);memory.Reported+=o=>observed.TrySetResult(o);
  var runtime=EsDailyTypedLiveRuntime.CreateNonfinancial(new(()=>t.EventNs!.Value),new(128,4*1024*1024,100000),"IN04.ExplicitNonfinancial");
  var bridge=new EsDailyTypedLiveSnapshotIngress(source,new Provider(runtime),memory,new FrozenClock());await bridge.StartAsync(CancellationToken.None);
  try
  {
   Assert.Equal("TypedAdmitted",bridge.Enqueue(new(t,kind)).Disposition);var outcome=await observed.Task.WaitAsync(TimeSpan.FromSeconds(5));
   Assert.Equal(EsDailyStrategyCode.MorningBull,outcome.Routing.Strategy);var snapshot=Assert.Single(outcome.Workflow!.Group.Snapshots);
   Assert.Equal(t.GeneratedNs,outcome.Trigger.GeneratedNs);Assert.Equal(t.SourceOrdinal,outcome.Trigger.SourceOrdinal);Assert.Null(snapshot.Facts.SnapshotHash);
   Assert.NotEmpty(outcome.Workflow.Decisions);Assert.All(outcome.Workflow.Decisions,d=>Assert.Equal(EsDailyStrategyCode.MorningBull,d.Snapshot.Strategy));
   Assert.False(runtime.Adapter.FinancialExecutionEnabled);Assert.False(runtime.Adapter.RequiresFinancialJoin);Assert.Equal(1,source.Reads);
  }
  finally{await bridge.StopAsync(CancellationToken.None);}
 }
 [Fact] public async Task Busy_ITI_and_milestone_do_not_queue_or_replay_after_current_evaluation()
 {
  var t=Trigger();var source=new Source(SingleBullSource(t));var memory=new EsDailyTypedLiveOutcomeMemory();using var entered=new ManualResetEventSlim();using var release=new ManualResetEventSlim();
  memory.Reported+=_=>{entered.Set();if(!release.Wait(TimeSpan.FromSeconds(5)))throw new TimeoutException("Release test observer.");};
  var runtime=EsDailyTypedLiveRuntime.CreateNonfinancial(new(()=>t.EventNs!.Value),new(128,4*1024*1024,100000),"IN04.ExplicitNonfinancial");var bridge=new EsDailyTypedLiveSnapshotIngress(source,new Provider(runtime),memory,new FrozenClock());await bridge.StartAsync(CancellationToken.None);
  try
  {
   Assert.Equal("TypedAdmitted",bridge.Enqueue(new(t,EsDailyDeliveryKind.LiveCompletion)).Disposition);Assert.True(await Task.Run(()=>entered.Wait(TimeSpan.FromSeconds(5))));
   var milestone=t with{OriginalTriggerId=Guid.NewGuid(),PublicationKind="PriceMilestone"};
   Assert.Equal("BusyNoQueue",bridge.Enqueue(new(milestone,EsDailyDeliveryKind.LivePriceObservation)).Disposition);
   Assert.Equal("Duplicate",bridge.Enqueue(new(milestone,EsDailyDeliveryKind.LivePriceObservation)).Disposition);
   Assert.Equal(1,source.Reads);
  }
  finally{release.Set();await bridge.StopAsync(CancellationToken.None);}
  Assert.Equal(1,runtime.Session.EvaluationCount);Assert.Equal(1,memory.Count);
 }
 [Fact] public async Task Intent_expiring_during_capture_is_not_evaluated_later_by_worker()
 {
  var t=Trigger();var clock=new MutableClock();var source=new CallbackSource(SingleBullSource(t),()=>clock.Now=clock.Now.AddSeconds(2));var memory=new EsDailyTypedLiveOutcomeMemory();var observed=new TaskCompletionSource<EsDailyTypedLiveOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);memory.Reported+=o=>observed.TrySetResult(o);
  var runtime=EsDailyTypedLiveRuntime.CreateNonfinancial(new(()=>t.EventNs!.Value),new(128,4*1024*1024,100000),"IN04.ExplicitNonfinancial");var bridge=new EsDailyTypedLiveSnapshotIngress(source,new Provider(runtime),memory,clock);await bridge.StartAsync(CancellationToken.None);
  try{Assert.Equal("TypedAdmitted",bridge.Enqueue(new(t,EsDailyDeliveryKind.LivePriceObservation)).Disposition);var outcome=await observed.Task.WaitAsync(TimeSpan.FromSeconds(5));Assert.Equal("EntrySignalNotCurrent",outcome.Routing.Code);Assert.Null(outcome.Workflow);Assert.Equal(0,runtime.Session.EvaluationCount);}
  finally{await bridge.StopAsync(CancellationToken.None);}
 }
 [Fact] public async Task Unsupported_clock_range_is_routing_error_instead_of_uncaught_overflow()
 {
  var t=Trigger();var clock=new MutableClock{Now=DateTimeOffset.MaxValue};var source=new Source(null);var memory=new EsDailyTypedLiveOutcomeMemory();var bridge=new EsDailyTypedLiveSnapshotIngress(source,new Provider(null),memory,clock);await bridge.StartAsync(CancellationToken.None);
  try{Assert.Equal("GenerationTimeUnavailable",bridge.Enqueue(new(t,EsDailyDeliveryKind.LiveCompletion)).Disposition);Assert.Equal(EsDailyRouteKind.Error,memory.Latest!.Routing.Kind);Assert.Equal(0,source.Reads);}
  finally{await bridge.StopAsync(CancellationToken.None);}
 }
 [Theory][InlineData(EsDailyDeliveryKind.LiveCompletion)][InlineData(EsDailyDeliveryKind.LivePriceObservation)]
 public async Task ITI_and_price_entry_interfaces_use_one_typed_strategy_not_four_commands(EsDailyDeliveryKind kind)
 {
  var t=Trigger();var input=Inputs(t,EsDailyStrategyCode.MorningBull,EsDailyStrategyCode.MorningBear);var bear=input.Source!.Targets[EsDailyStrategyCode.MorningBear];bear=bear with{Configuration=EsDailyField<EsDailyResolvedConfiguration>.Present(bear.Configuration.Value! with{Enabled=EsDailyField<EsDailyFlag>.Present(new(false))})};input=input with{Source=input.Source with{Targets=input.Source.Targets.SetItem(EsDailyStrategyCode.MorningBear,bear)}};var source=new Source(input.Source);var memory=new EsDailyTypedLiveOutcomeMemory();var ready=new TaskCompletionSource<EsDailyTypedLiveOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);memory.Reported+=o=>ready.TrySetResult(o);
  var bridge=new EsDailyTypedLiveSnapshotIngress(source,new Provider(Runtime(t)),memory,new FrozenClock());await bridge.StartAsync(CancellationToken.None);
  try{var receipt=bridge.Enqueue(new(t,kind));Assert.Equal("TypedAdmitted",receipt.Disposition);var outcome=await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));Assert.Equal(EsDailyStrategyCode.MorningBull,outcome.Routing.Strategy);Assert.Single(outcome.Workflow!.Group.Snapshots);Assert.All(outcome.Workflow.Decisions,d=>Assert.Equal(EsDailyStrategyCode.MorningBull,d.Snapshot.Strategy));Assert.Equal(1,source.Reads);Assert.Equal(0,receipt.DispatchAttempts);}
  finally{await bridge.StopAsync(CancellationToken.None);}
 }
 [Fact] public async Task Missing_qualified_live_financial_owner_is_reported_and_never_falls_back()
 {
  var t=Trigger();var source=new Source(null);var memory=new EsDailyTypedLiveOutcomeMemory();var bridge=new EsDailyTypedLiveSnapshotIngress(source,new Provider(null),memory,new FrozenClock());await bridge.StartAsync(CancellationToken.None);
  try{var r=bridge.Enqueue(new(t,EsDailyDeliveryKind.LiveCompletion));Assert.Equal("RoutingError",r.Disposition);Assert.Equal("LIVE_QUALIFIED_FINANCIAL_BINDING_UNAVAILABLE",memory.Latest!.Routing.Code);Assert.Equal(EsDailyRouteKind.Error,memory.Latest.Routing.Kind);Assert.Null(memory.Latest.Workflow);Assert.Equal(0,source.Reads);}
  finally{await bridge.StopAsync(CancellationToken.None);}
 }
 [Theory][InlineData(EsDailyDeliveryKind.Recovery)][InlineData(EsDailyDeliveryKind.CatchUp)][InlineData(EsDailyDeliveryKind.Unknown)]
 public async Task Operational_recovery_cannot_replay_entry_intent(EsDailyDeliveryKind kind)
 {var memory=new EsDailyTypedLiveOutcomeMemory();var bridge=new EsDailyTypedLiveSnapshotIngress(new Source(null),new Provider(null),memory,new FrozenClock());await bridge.StartAsync(CancellationToken.None);try{Assert.Equal("NonExecutableDelivery",bridge.Enqueue(new(Trigger(),kind)).Disposition);Assert.Equal(0,memory.Count);}finally{await bridge.StopAsync(CancellationToken.None);}}
 [Fact] public async Task Duplicate_source_identity_is_consumed_once_without_hashing()
 {var t=Trigger();var memory=new EsDailyTypedLiveOutcomeMemory();var bridge=new EsDailyTypedLiveSnapshotIngress(new Source(null),new Provider(null),memory,new FrozenClock());await bridge.StartAsync(CancellationToken.None);try{bridge.Enqueue(new(t,EsDailyDeliveryKind.LiveCompletion));Assert.Equal("Duplicate",bridge.Enqueue(new(t with{CapturedNs=123},EsDailyDeliveryKind.LiveCompletion)).Disposition);Assert.Equal(1,memory.Count);Assert.Equal("RoutingError",bridge.Enqueue(new(t with{SourceOrdinal=999},EsDailyDeliveryKind.LiveCompletion)).Disposition);Assert.Equal("SOURCE_IDENTITY_CONFLICT",memory.Latest!.Routing.Code);}finally{await bridge.StopAsync(CancellationToken.None);}}
 [Fact] public void Normal_DI_aliases_both_source_kinds_to_typed_owner_without_starting_services()
 {var services=new ServiceCollection();services.AddLogging();services.AddEsDailySnapshotCapture(new ConfigurationBuilder().Build(),"Tests");using var provider=services.BuildServiceProvider();Assert.Same(provider.GetRequiredService<IEsDailySnapshotIngress>(),provider.GetRequiredService<IEsDailyRealtimeSnapshotIngress>());Assert.IsType<EsDailyTypedLiveSnapshotIngress>(provider.GetRequiredService<IEsDailySnapshotIngress>());Assert.IsType<EsDailyUnavailableTypedLiveRuntimeProvider>(provider.GetRequiredService<IEsDailyTypedLiveRuntimeProvider>());}
 [Fact] public async Task Known_out_of_session_does_not_require_financial_provider()
 {var t=Trigger("09:29:59");var source=new Source(null);var memory=new EsDailyTypedLiveOutcomeMemory();var bridge=new EsDailyTypedLiveSnapshotIngress(source,new Provider(null),memory,new FrozenClock());await bridge.StartAsync(CancellationToken.None);try{Assert.Equal("OutsideEntryWindow",bridge.Enqueue(new(t,EsDailyDeliveryKind.LiveCompletion)).Disposition);Assert.Equal(EsDailyRouteKind.None,memory.Latest!.Routing.Kind);Assert.Equal(0,source.Reads);}finally{await bridge.StopAsync(CancellationToken.None);}}
 [Fact] public async Task Original_live_completion_partial_envelope_retains_full_source_calendar()
 {
  var t=Trigger() with{SourceEpoch=Guid.NewGuid().ToString("D")};var input=Inputs(t,EsDailyStrategyCode.MorningBull,EsDailyStrategyCode.MorningBear);var bear=input.Source!.Targets[EsDailyStrategyCode.MorningBear];bear=bear with{Configuration=EsDailyField<EsDailyResolvedConfiguration>.Present(bear.Configuration.Value! with{Enabled=EsDailyField<EsDailyFlag>.Present(new(false))})};input=input with{Source=input.Source with{Targets=input.Source.Targets.SetItem(EsDailyStrategyCode.MorningBear,bear)}};
  var source=new Source(input.Source);var memory=new EsDailyTypedLiveOutcomeMemory();var ready=new TaskCompletionSource<EsDailyTypedLiveOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);memory.Reported+=o=>ready.TrySetResult(o);var clock=new FrozenClock();var bridge=new EsDailyTypedLiveSnapshotIngress(source,new Provider(Runtime(t)),memory,clock);await bridge.StartAsync(CancellationToken.None);
  try
  {
   var live=new EsDailyLiveSnapshotIngress(bridge,clock,t.Namespace,t.EvaluationScopeId);var now=clock.GetUtcNow().UtcDateTime;
   var completion=new TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events.FuturesItiSignalGeneratedCompleteEvent{Id=Guid.NewGuid(),CommandId=t.OriginalTriggerId,EntityId=new("ES20261218",new DateOnly(2026,11,9),TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Daily),CreatedOn=now,ReceivedOn=now,GeneratedOnUtc=now,EventSource="Controlled.LiveCompletion",StrategyDelivery=TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesItiDeliveryOrigin.LiveIntake,SourceCursor=new("Controlled",1,1,Guid.Parse(t.SourceEpoch!),2,2,now,now)};
   Assert.Equal("TypedAdmitted",(await live.ReceiveAsync(completion)).Disposition);var outcome=await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));Assert.Equal(EsDailyStrategyCode.MorningBull,outcome.Routing.Strategy);Assert.Single(outcome.Workflow!.Group.Snapshots);Assert.Equal(EsDailyFieldStatus.Present,outcome.Workflow.Group.Snapshots.Single().Facts.InstrumentSession.Value!.FlattenNs.Status);Assert.Equal(t.SignalCreatedNs,outcome.Workflow.Group.Trigger.SignalCreatedNs);
  }
  finally{await bridge.StopAsync(CancellationToken.None);}
 }

}

