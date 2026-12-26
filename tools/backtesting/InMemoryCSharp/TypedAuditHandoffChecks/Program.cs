using System.Collections.Immutable;
using System.Text.Json;
using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
var json=EsDailySnapshotJson.CreateOptions();var checks=new List<string>();void Need(bool value,string name){if(!value)throw new Exception(name);checks.Add(name);}
var groups=Directory.GetFiles(args[0],"*.json").Select(p=>JsonDocument.Parse(File.ReadAllBytes(p))).ToArray();
ImmutableArray<EsDailyOperatorResult> Results(JsonDocument d)=>d.RootElement.GetProperty("facts").GetProperty("results").EnumerateArray().Select(e=>e.Deserialize<EsDailyOperatorResult>(json)!).ToImmutableArray();
var approved=groups.Select(Results).Single(g=>g.Any(FinancialTypedAuditHandoffBoundary.RequiresHandoff));
var noTrade=groups.Where(g=>!Results(g).Any(FinancialTypedAuditHandoffBoundary.RequiresHandoff)).ToArray();Need(noTrade.Length>=2,"Two genuine recorded No Trade groups available");
var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var quote=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var appended=0;var first=0;
var limits=new EsDailyCanonicalLimits(128,4*1024*1024,100000);var bounds=new EsDailyAuditSinkOptions(10000,256*1024*1024,1000,32*1024*1024,64,TimeSpan.FromSeconds(5),TimeSpan.FromSeconds(1),TimeSpan.FromSeconds(10));
await using var sink=new EsDailyBoundedAuditSink(async(e,ct)=>{if(Interlocked.Increment(ref first)==1){entered.TrySetResult();await quote.Task.WaitAsync(ct);}Interlocked.Increment(ref appended);return new(true,null,null,true,true);},bounds,limits);await sink.StartAsync();
var drainCalls=0;async Task<EsDailyAuditSinkStatus> Drain(CancellationToken ct){drainCalls++;await sink.DrainAsync(ct);return sink.Status;}
async Task Record(JsonDocument d){var facts=d.RootElement.GetProperty("facts");var snapshots=facts.GetProperty("snapshots").EnumerateArray().Select(e=>e.Deserialize<EsDailyStrategySnapshot>(json)!).ToDictionary(s=>s.Identity.EvaluationId);foreach(var s in snapshots.Values)await sink.RecordSnapshotAsync(s,default);foreach(var r in Results(d))await sink.RecordAsync(snapshots[r.Identity.EvaluationId],r,default);}
await Record(noTrade[0]);await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));var failures=0;
var performed=await FinancialTypedAuditHandoffBoundary.DrainBeforeHandoffAsync(Results(noTrade[0]),Drain,()=>failures++,default);
Need(!performed&&drainCalls==0&&sink.Status.RetainedItems>0,"No Trade returns with bounded pending audit instead of waiting for next quote");
var nextAdmitted=false;async Task NextSameRaw(){await FinancialPreparedAuditBoundary.BeforeGroupAsync(Drain,default);nextAdmitted=true;}
var sameRaw=NextSameRaw();Need(!sameRaw.IsCompleted&&!nextAdmitted,"Existing next-group fence also retains same-raw duplicate-group ordering");
var quoteApplied=false;async Task NextNativeQuoteAndDrain(){quoteApplied=true;quote.TrySetResult();await Drain(default);}
await NextNativeQuoteAndDrain();await sameRaw;Need(quoteApplied&&nextAdmitted&&appended==28&&sink.Status.Finalized==4,"Quote delegate precedes native audit drain; all first-group audit records persist");
await Record(noTrade[1]);Need(!await FinancialTypedAuditHandoffBoundary.DrainBeforeHandoffAsync(Results(noTrade[1]),Drain,()=>failures++,default),"Last No Trade still defers its own drain");await Drain(default);
Need(appended==56&&sink.Status.Committed==56&&sink.Status.Finalized==8&&sink.Status.RetainedItems==0,"EOF drain persists every snapshot, decision and finalization across two groups");
var good=sink.Status;var wait=new TaskCompletionSource<EsDailyAuditSinkStatus>(TaskCreationOptions.RunContinuationsAsynchronously);var handoffs=0;
async Task Entry(){var drained=await FinancialTypedAuditHandoffBoundary.DrainBeforeHandoffAsync(approved,_=>wait.Task,()=>failures++,default);Need(drained,"Approved entry reports synchronous audit drain");handoffs++;}
var entry=Entry();Need(!entry.IsCompleted&&handoffs==0,"Actual RiskApproved plus Evaluated cannot hand off before durable audit confirmation");wait.SetResult(good);await entry;Need(handoffs==1,"Exactly one entry handoff follows confirmed audit");
foreach(var bad in new[]{good with{Dropped=1},good with{AppendUnconfirmed=1},good with{DeliveryUnconfirmed=1},good with{UnjoinedAppends=1}}){try{await FinancialTypedAuditHandoffBoundary.DrainBeforeHandoffAsync(approved,_=>Task.FromResult(bad),()=>failures++,default);throw new Exception("Bad audit permitted handoff");}catch(InvalidOperationException e)when(e.Message=="FINANCIAL.TYPED.AUDIT_UNCONFIRMED_NO_HANDOFF"){checks.Add("Unconfirmed/dropped audit fences entry");}}
Need(failures==4,"Each failed confirmation remains observable");
var risk=approved.Single(FinancialTypedAuditHandoffBoundary.RequiresHandoff);
foreach(var result in new[]{risk with{ExecutionStatus=EsDailyExecutionStatus.Failed},risk with{Operator=EsDailyOperator.OrderComposition},risk with{BusinessDecision=EsDailyBusinessDecision.NoDecision}}){var called=false;var drained=await FinancialTypedAuditHandoffBoundary.DrainBeforeHandoffAsync([result],_=>{called=true;return Task.FromResult(good);},()=>failures++,default);Need(!called&&!drained,"Approval-only, wrong-stage or failed results cannot trigger a financial handoff boundary");}
Need(FinancialTypedAuditHandoffBoundary.DescribeBoundary(true)=="AfterApprovedTypedGroupBeforeFinancialHandoff"&&FinancialTypedAuditHandoffBoundary.DescribeBoundary(false)=="BeforeNextGroupAndFinalShutdown","Observation boundary names distinguish performed and deferred drain");
using(var cancelled=new CancellationTokenSource()){cancelled.Cancel();try{await FinancialTypedAuditHandoffBoundary.DrainBeforeHandoffAsync(Results(noTrade[0]),Drain,()=>failures++,cancelled.Token);throw new Exception("Cancellation ignored");}catch(OperationCanceledException){checks.Add("Cancellation remains enforced for non-entry groups");}}
await sink.StopAsync();Need(sink.WriterCompletion.IsCompletedSuccessfully,"Independent audit writer joins after final drain");
File.WriteAllText(args[1],JsonSerializer.Serialize(new{Schema="TypedFinancial.ConditionalAuditBoundaryChecks.v1",Passed=true,Checks=checks.Count,Results=checks,ActualBoundedSinkAppends=appended,Finalized=sink.Status.Finalized,FinancialEffects=false,DatabaseCommands=false,QuoteDelegateIsControlledTestOnly=true,KnownConstraint="Same-raw second group still waits at unchanged before-next-group boundary; this test does not claim arbitrary same-coordinate exit scheduling."},new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine("PASS "+checks.Count);
