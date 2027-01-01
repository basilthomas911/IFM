using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Shared.StatusConsole.Events;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class WorkflowConsoleObserverTests
{
 static (EsDailyStrategySnapshot Snapshot,EsDailyOperatorResult[] Results) Fixture()
 {
  var identity=new EsDailyIdentity(new("EsDailyStrategySnapshot"),"Development","scope",Guid.NewGuid(),"evaluation","snapshot","group",EsDailyStrategyCode.MorningBull,"Daily","UnitOnly");
  var at=1793802603000001000L;
  var snapshot=new EsDailyStrategySnapshot{Identity=identity,ObservationCut=EsDailyField<EsDailyObservationCut>.Present(new(){GeneratedNs=EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"nanoseconds","UnitOnly",ExactText:at.ToString(CultureInfo.InvariantCulture)))})};
  var results=Enum.GetValues<EsDailyOperator>().Select(op=>new EsDailyOperatorResult{Identity=identity,SnapshotHash=new string('a',64),Operator=op,ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=op==EsDailyOperator.RegimeDiscovery?EsDailyBusinessDecision.NotEligible:EsDailyBusinessDecision.BlockedByUpstream,ReasonCode="UnitOnly",Explanation="Actual no candidate",DecisionId=Guid.NewGuid().ToString("D"),EvaluatorVersion="UnitOnly"}).ToArray();
  return(snapshot,results);
 }
 [Fact]public void Actual_complete_no_trade_has_stable_identity_original_time_and_concise_prefix()
 {
  var (snapshot,results)=Fixture();var first=EsDailyWorkflowConsoleObserver.Create(snapshot,results)!;var again=EsDailyWorkflowConsoleObserver.Create(snapshot,results)!;
  Assert.Equal(first.Id,again.Id);Assert.Equal(new DateTime(2026,11,4,14,30,3,DateTimeKind.Utc).AddTicks(10),first.StatusConsoleLog.StatusDate);Assert.StartsWith("No Trade: ",first.StatusConsoleLog.Message);Assert.DoesNotContain("Workflow:",first.StatusConsoleLog.Message);
 }
 [Theory][InlineData(1)][InlineData(2)][InlineData(3)][InlineData(4)][InlineData(5)]
 public void Terminal_console_preserves_exact_saved_explanation_without_whitespace_rewrite_or_truncation(int count)
 {
  var (snapshot,results)=Fixture();results=results.Take(count).Select((r,i)=>r with{BusinessDecision=i==count-1?EsDailyBusinessDecision.NotEligible:i switch{2=>EsDailyBusinessDecision.Selected,3=>EsDailyBusinessDecision.Composed,_=>EsDailyBusinessDecision.Eligible}}).ToArray();
  var explanation="Observed  2.50 points; required 3.00 points.\n"+new string('x',220);results[^1]=results[^1] with{Explanation=explanation};var message=EsDailyWorkflowConsoleObserver.Create(snapshot,results)!;
  Assert.Equal("No Trade: "+results[^1].Operator+": "+explanation,message.StatusConsoleLog.Message);
 }
 [Theory][InlineData("No Trade.")][InlineData("No Trade:")][InlineData("Strategy Error.")][InlineData("Strategy Error:")][InlineData("Order Submitted.")][InlineData("Order Submitted:")]
 public void Outcome_already_in_saved_explanation_is_not_prefixed_again(string prefix)
 {
  var (snapshot,results)=Fixture();var explanation=prefix+" Observed  2.50; required 3.00.\n";results[0]=results[0] with{Explanation=explanation};Assert.Equal(explanation,EsDailyWorkflowConsoleObserver.Create(snapshot,results)!.StatusConsoleLog.Message);
 }
 [Fact]public void Technical_missing_inputs_are_errors_and_risk_approval_or_partial_is_never_submission_or_no_trade()
 {
  var (snapshot,results)=Fixture();results[0]=results[0] with{BusinessDecision=EsDailyBusinessDecision.InputUnavailable};Assert.StartsWith("Strategy Error: ",EsDailyWorkflowConsoleObserver.Create(snapshot,results)!.StatusConsoleLog.Message);
  for(var i=0;i<results.Length;i++)results[i]=results[i] with{BusinessDecision=i switch{2=>EsDailyBusinessDecision.Selected,3=>EsDailyBusinessDecision.Composed,4=>EsDailyBusinessDecision.RiskApproved,_=>EsDailyBusinessDecision.Eligible}};
  Assert.Null(EsDailyWorkflowConsoleObserver.Create(snapshot,results));Assert.Null(EsDailyWorkflowConsoleObserver.Create(snapshot,results[..4]));results[0]=results[0] with{ExecutionStatus=EsDailyExecutionStatus.Running};Assert.Null(EsDailyWorkflowConsoleObserver.Create(snapshot,results));
 }
 [Theory][InlineData(1)][InlineData(2)][InlineData(3)][InlineData(4)][InlineData(5)]
 public void Every_actual_terminal_prefix_emits_one_no_trade_without_requiring_risk_manager(int count)
 {
  var (snapshot,results)=Fixture();results=results.Take(count).Select((r,i)=>r with{BusinessDecision=i==count-1?EsDailyBusinessDecision.NotEligible:i switch{2=>EsDailyBusinessDecision.Selected,3=>EsDailyBusinessDecision.Composed,_=>EsDailyBusinessDecision.Eligible}}).ToArray();
  var message=EsDailyWorkflowConsoleObserver.Create(snapshot,results);Assert.NotNull(message);Assert.StartsWith("No Trade: "+results[^1].Operator+":",message.StatusConsoleLog.Message);
 }
 [Fact]public void Source_event_or_completion_time_is_not_used_when_generated_time_is_missing()
 {
  var (snapshot,results)=Fixture();var cut=snapshot.ObservationCut.Value!;snapshot=snapshot with{ObservationCut=EsDailyField<EsDailyObservationCut>.Present(cut with{GeneratedNs=new(),OriginalCreatedOnNs=cut.GeneratedNs,ExchangeEventNs=cut.GeneratedNs})};Assert.Null(EsDailyWorkflowConsoleObserver.Create(snapshot,results[..1]));
 }
 [Fact]public async Task Actual_observer_publishes_completed_source_once_through_existing_console_producer()
 {
  var producer=Substitute.For<IStatusConsoleEventProducer>();producer.IsRunning.Returns(true);
  var messages=new List<StatusConsoleLoggedEvent>();var complete=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  producer.PublishConsoleAsync(Arg.Any<StatusConsoleLoggedEvent>()).Returns(call=>{messages.Add(call.Arg<StatusConsoleLoggedEvent>()!);if(messages.Count==2)complete.TrySetResult();return ValueTask.CompletedTask;});
  using var observer=new EsDailyWorkflowConsoleObserver(producer,NullLogger<EsDailyWorkflowConsoleObserver>.Instance);await observer.StartAsync(CancellationToken.None);
  var (snapshot,results)=Fixture();foreach(var result in results)await observer.AfterAsync(snapshot,result,CancellationToken.None);
  foreach(var result in results)await observer.AfterAsync(snapshot,result,CancellationToken.None);
  var next=snapshot with{Identity=snapshot.Identity with{SnapshotId="next"}};foreach(var result in results)await observer.AfterAsync(next,result with{Identity=next.Identity},CancellationToken.None);
  await complete.Task.WaitAsync(TimeSpan.FromSeconds(5));await observer.StopAsync(CancellationToken.None);
  Assert.Equal(2,messages.Count);Assert.All(messages,m=>Assert.StartsWith("No Trade: ",m.StatusConsoleLog.Message));Assert.NotEqual(messages[0].Id,messages[1].Id);
 }
 [Fact]public async Task Observer_publishes_first_stage_terminal_without_any_downstream_callback()
 {
  var producer=Substitute.For<IStatusConsoleEventProducer>();producer.IsRunning.Returns(true);var completed=new TaskCompletionSource<StatusConsoleLoggedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
  producer.PublishConsoleAsync(Arg.Any<StatusConsoleLoggedEvent>()).Returns(call=>{completed.TrySetResult(call.Arg<StatusConsoleLoggedEvent>()!);return ValueTask.CompletedTask;});
  using var observer=new EsDailyWorkflowConsoleObserver(producer,NullLogger<EsDailyWorkflowConsoleObserver>.Instance);await observer.StartAsync(CancellationToken.None);var (snapshot,results)=Fixture();await observer.AfterAsync(snapshot,results[0],CancellationToken.None);var message=await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));Assert.StartsWith("No Trade: RegimeDiscovery:",message.StatusConsoleLog.Message);await observer.StopAsync(CancellationToken.None);
 }
 [Fact]public async Task Snapshot_submission_requires_actual_tracked_source_matching_opening_acceptance_and_preserves_receipt_time()
 {
  var producer=Substitute.For<IStatusConsoleEventProducer>();producer.IsRunning.Returns(true);
  var messages=new List<StatusConsoleLoggedEvent>();var drained=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  producer.PublishConsoleAsync(Arg.Any<StatusConsoleLoggedEvent>()).Returns(call=>{var message=call.Arg<StatusConsoleLoggedEvent>()!;messages.Add(message);if(message.StatusConsoleLog.Message.StartsWith("No Trade:",StringComparison.Ordinal))drained.TrySetResult();return ValueTask.CompletedTask;});
  using var observer=new EsDailyWorkflowConsoleObserver(producer,NullLogger<EsDailyWorkflowConsoleObserver>.Instance);await observer.StartAsync(CancellationToken.None);
  var (snapshot,results)=Fixture();snapshot=snapshot with{InstrumentSession=EsDailyField<EsDailyInstrumentSession>.Present(new(){Contract=EsDailyField<string>.Present("ESH27")})};
  var technical=Guid.NewGuid();var operation=Guid.NewGuid();var at=new DateTime(2026,11,4,14,30,5,DateTimeKind.Utc);
  var grant=new EsDailyExecutionGrant{GrantId=Guid.NewGuid(),GrantRevision=7,ExactContract="ESH27",AccountAlias="dev"};
  var input=new EsDailySnapshotRiskInputEnvelope(EsDailySnapshotRiskInputCodec.Version,technical,snapshot.Identity.EvaluationId,snapshot,[]);
  var request=new BrokerOrderRequest("dev",BrokerEnvironment.Emulator,"opening-order",operation,Guid.NewGuid(),BrokerOrderShape.FuturesOutright,false,[new(Guid.NewGuid(),"ESH27",1,null,null,null,50)],6000,5900,6100,.25m,at.AddMinutes(1),"approval","contract",1000,100);
  var identity=new BrokerSubmissionIdentity(operation,11,"lane",technical,"consumption",1,2,3,4,grant.GrantId,grant.GrantRevision);
  var order=new BrokerRecoveredSubmission(request,identity,1,0,false,false);
  var accepted=new BrokerDispatchReceipt(BrokerDispatchOutcome.AcceptedForDispatch,operation,"opening-order","accepted","Actual broker acceptance",at);
  var coverage=new BrokerSubmissionRecovery("dev",11,1,1,0,new("dev","USD",100000,100000,true,true,1,at,[]),[order],[],[identity],[accepted]);
  observer.ObserveFinancialCoverage(coverage); // No tracked snapshot financial request: never infer a legacy association.
  observer.TrackOpening(input,grant,11);
  observer.ObserveFinancialCoverage(coverage with{Receipts=[]}); // Actual opening proposal still pending.
  observer.ObserveFinancialCoverage(coverage with{Receipts=[accepted with{Outcome=BrokerDispatchOutcome.OutcomeUnknown}]});
  observer.ObserveFinancialCoverage(coverage with{Receipts=[accepted with{OperationId=Guid.NewGuid()}]});
  observer.ObserveFinancialCoverage(coverage with{Orders=[order with{Request=request with{IsClosing=true}}]});
  observer.ObserveFinancialCoverage(coverage with{Orders=[order with{Identity=identity with{DecisionId=Guid.NewGuid()}}]});
  observer.ObserveFinancialCoverage(coverage with{Orders=[order with{Identity=identity with{GrantId=Guid.NewGuid()}}]});
  observer.ObserveFinancialCoverage(coverage with{Orders=[order with{Identity=identity with{OwnerEpoch=12}}]});
  observer.ObserveFinancialCoverage(coverage with{AccountAlias="foreign"});
  observer.ObserveFinancialCoverage(coverage);
  observer.ObserveFinancialCoverage(coverage with{Orders=[order with{Filled=true,FilledUnits=1}],Account=coverage.Account with{CashBalance=99000}});
  foreach(var result in results)await observer.AfterAsync(snapshot,result,CancellationToken.None); // Queue barrier after the financial observations.
  await drained.Task.WaitAsync(TimeSpan.FromSeconds(5));await observer.StopAsync(CancellationToken.None);
  Assert.Equal(2,messages.Count);var submitted=Assert.Single(messages,m=>m.StatusConsoleLog.Message.StartsWith("Order Submitted:",StringComparison.Ordinal));
  Assert.Equal(at,submitted.StatusConsoleLog.StatusDate);Assert.Equal(at,submitted.ReceivedOn);Assert.Contains("ESH27",submitted.StatusConsoleLog.Message);Assert.Contains("trade 4",submitted.StatusConsoleLog.Message);
 }
}
