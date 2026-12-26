using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.Selection;
namespace Ifm.InMemoryCSharp;
public static class CampaignRunner
{
 const string Scope="Nonfinancial pure-model/fault-port qualification only. No actual account owner, broker, emulator, grant, order or ledger route is installed.";
 public static async Task<CampaignCaseResult> RunCaseAsync(PreparedWave prepared,CampaignInputManifest inputs,CampaignCase test,CancellationToken caller)
 {
  var started=Stopwatch.GetTimestamp();var allocation=GC.GetTotalAllocatedBytes(false);var run=Guid.NewGuid();FaultScript.Validate(test.Script);
  if(test.Kind=="MalformedLoad")return Malformed(inputs,test,run,started,allocation);
  using var deadline=CancellationTokenSource.CreateLinkedTokenSource(caller);deadline.CancelAfter(TimeSpan.FromSeconds(120));using var injected=CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
  var script=test.Script.Faults.IsEmpty?FaultScriptDispatcher.NoFault:new FaultScriptDispatcher(test.Script);
  var item=FinancialSchedule.Prepare(prepared,new(run,"IM.FaultCampaign",run.ToString("N"),prepared.Contract,prepared.Day,Guid.NewGuid(),prepared.Context.StartExclusiveOrdinal-1))[0];
  var modeled=CampaignRiskInput.SyntheticModel(item.SourceView!,item.Trigger,prepared.Context.Inputs["case"].Sha256);
  var source=new CampaignSource(modeled,script,item.OriginalRawOrdinal);var sink=new CampaignSink();var observer=new PreparedWorkflowFaultObserver(script,prepared);sink.Observer=observer;
  var handoff=new CampaignHandoff(script,sink,item.OriginalRawOrdinal,injected);
  using var selection=new EsDailySnapshotSelectionCoordinator(TimeProvider.System,_=>TimeProvider.System.GetUtcNow()+TimeSpan.FromSeconds(2),CampaignPreparation.Limits,4,16);
  var workflow=new EsDailySnapshotWorkflow(sink,PhysicalNs,CampaignPreparation.Limits,"PhysicalUtc",new EsDailySnapshotMarketPolicy(),selection,new EsDailySnapshotCompositionPolicy(),new EsDailySnapshotRiskPolicy(CampaignPreparation.Limits),handoff,observer);
  var capture=new EsDailySnapshotIngress(source,new CampaignDispatcher(workflow),_=>Mapping(),CampaignPreparation.Limits,8);
  var serial=new EsDailySerializedSnapshotIngress(capture,new(1,8*1024*1024,TimeSpan.FromSeconds(10),TimeSpan.FromSeconds(10),TimeSpan.FromSeconds(5)),TimeProvider.System);
  await serial.StartAsync(deadline.Token);string? duplicate=null;
  try{
   var request=new EsDailySnapshotIngressRequest(item.Trigger,EsDailyDeliveryKind.CaseFeedCompletion);
   var receipt=serial.Enqueue(request,injected.Token);if(receipt.Disposition!="Queued")throw new InvalidDataException("IM.CAMPAIGN.ENTRY_NOT_QUEUED:"+receipt.Disposition);
   if(source.Duplicate is{} duplicateFault){duplicate=serial.Enqueue(request,injected.Token).Disposition;if(duplicate=="Duplicate")script.Observe(duplicateFault.Name,FaultObservedOutcome.DuplicateSuppressed,"ActualSerializedIngress.Duplicate");}
   // Injected cancellation is not permission to abandon owned work. Observe its actual join using the independent physical deadline.
   await serial.Dispatcher.WhenIdleAsync().WaitAsync(deadline.Token);
  }finally{using var join=new CancellationTokenSource(TimeSpan.FromSeconds(5));await serial.StopAsync(join.Token);}
  observer.ObserveFailures(workflow.ObserverFailures);
  var decisions=sink.Decisions.ToImmutableArray();var snapshots=sink.Snapshots.ToImmutableArray();
  if(source.Missing is{} missing&&decisions.Any(d=>d.Identity.StrategyCode==EsDailyStrategyCode.MorningBull&&d.Operator==EsDailyOperator.RegimeDiscovery&&d.BusinessDecision==EsDailyBusinessDecision.InputUnavailable&&d.Explanation.Contains("DcIndicators.Ema20",StringComparison.Ordinal)))script.Observe(missing.Name,FaultObservedOutcome.InputUnavailable,"ActualRegime.TypedMissingEma20");
  var error=serial.LastDispatchReceipt?.Failures is{} failures&&!failures.IsDefaultOrEmpty?string.Join("; ",failures.Select(f=>f.Category+":"+f.Explanation)):null;
  var outcome=handoff.Disposition=="CancelledBeforeExecutionAdapter"?"Cancelled":handoff.Disposition=="KnownPreHandoffRejected"?"Rejected":workflow.ObserverFailureCount>0||decisions.Any(d=>d.ExecutionStatus==EsDailyExecutionStatus.Failed)?"Error":source.Missing is not null?"InputUnavailable":"ExecutionDisabled";
  var evidence=script.Evidence();var passed=outcome==test.ExpectedExecutionOutcome&&handoff.Calls==test.ExpectedHandoffCalls&&snapshots.Length==4&&decisions.Length==20&&workflow.AuditFailureCount==0&&evidence.All(e=>e.Verdict==FaultVerdict.Matched)&&serial.Dispatcher.Status.Joined&&serial.Dispatcher.Status.OwnedBatches==0;
  foreach(var fault in test.Script.Faults.Where(f=>f.Selector.Point==FaultBoundaryPoint.Operator))
  {
   var stage=Enum.Parse<EsDailyOperator>(fault.Selector.Operator.ToString());var target=decisions.SingleOrDefault(d=>d.Identity.StrategyCode==EsDailyStrategyCode.MorningBull&&d.Operator==stage);
   if(target is null){passed=false;continue;}
   if(fault.Selector.Timing==FaultBoundaryTiming.Before)passed&=target.ExecutionStatus==EsDailyExecutionStatus.Failed&&target.ReasonCode=="PIPELINE.TECHNICAL_FAILURE";
   else passed&=CampaignAfterOperatorExpectation.Matches(stage,target,decisions,workflow.ObserverFailures,handoff.Calls);
  }
  if(source.Missing is not null)passed&=snapshots.Single(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull).DcIndicators.Value!.Ema20.Status==EsDailyFieldStatus.NotAvailableAtCapture;
  if(test.Name.Contains("duplicate",StringComparison.Ordinal)&&(duplicate!="Duplicate"||serial.Dispatcher.Status.Completed!=1))passed=false;
  return new(test.Name,run,outcome,passed?"Passed":"Failed",Scope,false,handoff.Calls,0,handoff.Disposition,snapshots,decisions,workflow.ObserverFailures,evidence,null,serial.Dispatcher.Status.LastDisposition,Bound(error),Stopwatch.GetElapsedTime(started).TotalMilliseconds,GC.GetTotalAllocatedBytes(false)-allocation);
 }
 static CampaignCaseResult Malformed(CampaignInputManifest inputs,CampaignCase test,Guid run,long started,long allocation)
 {
  string outcome="UnexpectedSuccess",observed="None";string? error=null;
  try{_ = CampaignPreparation.Context(inputs,inputs.MalformedCase);}catch(System.Text.Json.JsonException e){outcome="InvalidFixture";observed=e.GetType().Name;error=e.Message;}catch(Exception e){outcome="Error";observed=e.GetType().Name;error=e.Message;}
  var pass=outcome==test.ExpectedExecutionOutcome;
  return new(test.Name,run,outcome,pass?"Passed":"Failed",Scope,false,0,0,null,[],[],[],[],new(test.Name,"Package.Load",true,true,true,observed,pass?"Matched":"Mismatched"),null,Bound(error),Stopwatch.GetElapsedTime(started).TotalMilliseconds,GC.GetTotalAllocatedBytes(false)-allocation);
 }
 static long PhysicalNs()=>checked((DateTimeOffset.UtcNow.UtcTicks-DateTime.UnixEpoch.Ticks)*100);
 static string? Bound(string? text)=>text is{Length:>512}?text[..512]:text;
 static EsDailyClockMapping Mapping(){EsDailyNumber N(long n)=>new(EsDailyNumericType.Int64,"nanoseconds","IM.IdentityClock",ExactText:n.ToString(CultureInfo.InvariantCulture));return new("Identity","1","UTC","UTC","PhysicalUtc",N(0),N(0),N(1),N(1));}
}
