using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.StatusConsole;
using TomasAI.IFM.Shared.StatusConsole.Events;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;
using TomasAI.IFM.Shared.StatusConsole.ViewModels;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Best-effort display-only Development notification. Observer admission retains references;
/// formatting and transport run independently and cannot fence strategy or financial admission.</summary>
public sealed partial class EsDailyWorkflowConsoleObserver(IStatusConsoleEventProducer producer,ILogger<EsDailyWorkflowConsoleObserver> logger)
 : BackgroundService,IEsDailySnapshotWorkflowObserver
{
 readonly Channel<(EsDailyStrategySnapshot? Snapshot,EsDailyOperatorResult? Result,StatusConsoleLoggedEvent? Console)> pending=Channel.CreateBounded<(EsDailyStrategySnapshot?,EsDailyOperatorResult?,StatusConsoleLoggedEvent?)>(new BoundedChannelOptions(512){SingleReader=true,FullMode=BoundedChannelFullMode.Wait});
 long dropped;
 public long Dropped=>Interlocked.Read(ref dropped);
 public ValueTask BeforeAsync(EsDailyStrategySnapshot snapshot,EsDailyOperator stage,CancellationToken token)=>ValueTask.CompletedTask;
 public ValueTask AfterAsync(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult result,CancellationToken token)
 {
  if(!pending.Writer.TryWrite((snapshot,result,null)))Interlocked.Increment(ref dropped);
  return ValueTask.CompletedTask;
 }
 protected override async Task ExecuteAsync(CancellationToken token)
 {
  var groups=new Dictionary<string,List<EsDailyOperatorResult>>(StringComparer.Ordinal);
  var emitted=new HashSet<Guid>();var order=new Queue<Guid>();
  try{await foreach(var fact in pending.Reader.ReadAllAsync(token).ConfigureAwait(false))
  {
   if(fact.Console is{} financial){await Publish(financial).ConfigureAwait(false);continue;}
   var snapshot=fact.Snapshot!;var result=fact.Result!;var key=snapshot.Identity.SnapshotId;
   if(!groups.TryGetValue(key,out var results))
   {if(groups.Count>=256){groups.Remove(groups.Keys.First());Interlocked.Increment(ref dropped);}groups[key]=results=[];}
   results.RemoveAll(r=>r.Operator==result.Operator);results.Add(result);
   if(EsDailyProcessedDecisionSequence.Continues(result.Operator,result.ExecutionStatus,result.BusinessDecision))continue;
   groups.Remove(key);var message=Create(snapshot,results);
   if(message is not null)await Publish(message).ConfigureAwait(false);
  }}catch(OperationCanceledException)when(token.IsCancellationRequested){}
  async Task Publish(StatusConsoleLoggedEvent message)
  {
   if(emitted.Contains(message.Id))return;
   try
   {
    if(!producer.IsRunning)await producer.StartAsync(message.Subject.ActorId).ConfigureAwait(false);
    await producer.PublishConsoleAsync(message).ConfigureAwait(false);
    emitted.Add(message.Id);order.Enqueue(message.Id);if(order.Count>1024)emitted.Remove(order.Dequeue());
   }
   catch(Exception error)when(!token.IsCancellationRequested){logger.LogWarning(error,"Development workflow console publication failed for {EventId}",message.Id);}
  }
 }
 public override async Task StopAsync(CancellationToken token){pending.Writer.TryComplete();await base.StopAsync(token).ConfigureAwait(false);}
 public static StatusConsoleLoggedEvent? Create(EsDailyStrategySnapshot snapshot,IReadOnlyCollection<EsDailyOperatorResult> results)
 {
  if(results.Count is<1 or>5||results.Select(r=>r.Operator).Distinct().Count()!=results.Count||results.Any(r=>r.Identity!=snapshot.Identity||r.ExecutionStatus is EsDailyExecutionStatus.Pending or EsDailyExecutionStatus.Running))return null;
  var ordered=results.OrderBy(r=>r.Operator).ToArray();
  for(var i=0;i<ordered.Length;i++)if(ordered[i].Operator!=(EsDailyOperator)(i+1))return null;
  var reason=ordered.FirstOrDefault(r=>!EsDailyProcessedDecisionSequence.Continues(r.Operator,r.ExecutionStatus,r.BusinessDecision));
  // A positive risk decision is pending financial evidence, never No Trade or Order Submitted.
  if(reason is null||reason.BusinessDecision==EsDailyBusinessDecision.BlockedByUpstream||EsDailyProcessedDecisionSequence.Positive(reason.Operator,reason.ExecutionStatus,reason.BusinessDecision))return null;
  if(ordered.SkipWhile(r=>!ReferenceEquals(r,reason)).Skip(1).Any(r=>r.BusinessDecision!=EsDailyBusinessDecision.BlockedByUpstream))return null;
  var failed=reason.ExecutionStatus!=EsDailyExecutionStatus.Evaluated||reason.BusinessDecision is null or EsDailyBusinessDecision.InputUnavailable or EsDailyBusinessDecision.ConfigurationUnavailable or EsDailyBusinessDecision.NoDecision;
  var field=snapshot.ObservationCut.Value;var original=field?.GeneratedNs is{Status:EsDailyFieldStatus.Present}?field.GeneratedNs:field?.SignalCreatedNs;
  if(original?.Status!=EsDailyFieldStatus.Present||!long.TryParse(original.Value?.ExactText,NumberStyles.Integer,CultureInfo.InvariantCulture,out var ns))return null;
  DateTime at;try{at=DateTime.UnixEpoch.AddTicks(ns/100);}catch(ArgumentOutOfRangeException){return null;}
  var explanation=reason.Explanation;
  var message=explanation.StartsWith("No Trade:",StringComparison.Ordinal)||explanation.StartsWith("Order Submitted:",StringComparison.Ordinal)||explanation.StartsWith("Strategy Error:",StringComparison.Ordinal)||explanation.StartsWith("No Trade.",StringComparison.Ordinal)||explanation.StartsWith("Order Submitted.",StringComparison.Ordinal)||explanation.StartsWith("Strategy Error.",StringComparison.Ordinal)?explanation:(failed?"Strategy Error":"No Trade")+": "+reason.Operator+": "+explanation;
  var id=new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"EsDailyWorkflowConsole/v1/{snapshot.Identity.Namespace}/{snapshot.Identity.EvaluationScopeId}/{snapshot.Identity.SnapshotId}")).AsSpan(0,16));
  return new(){Id=id,CommandId=id,Subject=new(ActorType.Notify,StatusConsoleLoggedEvent.Actor,StatusConsoleLoggedEvent.Verb,LogSourceType.Trade.ToString()),EntityId=new(LogSourceType.Trade.ToString()),ReceivedOn=at,
   StatusConsoleLog=new(at,0,LogSourceType.Trade,message)};
 }
}
