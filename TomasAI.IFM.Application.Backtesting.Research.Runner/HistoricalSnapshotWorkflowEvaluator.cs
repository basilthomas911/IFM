using System.Collections.Concurrent;
using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.Selection;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner;

public sealed record HistoricalSnapshotGroupResult(string Route,string GroupId,
 ImmutableArray<EsDailyStrategySnapshot> Snapshots,ImmutableArray<EsDailyOperatorResult> Decisions,
 bool FinancialActionsPerformed,bool ObservedMarketAndFinancialParityQualified);
/// <summary>Research comparison consumes the same C# workflow, with bounded volatile claims and no financial port.</summary>
public sealed class HistoricalSnapshotWorkflowEvaluator:IDisposable
{
 readonly EsDailyCanonicalLimits limits;readonly TimeProvider time;readonly TimeSpan budget;
 readonly Sink sink=new();readonly EsDailySnapshotSelectionCoordinator selection;readonly EsDailySnapshotWorkflow workflow;
 readonly SemaphoreSlim serial=new(1,1);DateTimeOffset deadline;bool disposed;
 sealed class Sink:IEsDailySnapshotDecisionSink
 {
  public readonly ConcurrentQueue<EsDailyOperatorResult> Results=new();
  public ValueTask RecordAsync(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult result,CancellationToken token){Results.Enqueue(result);return ValueTask.CompletedTask;}
 }
 public HistoricalSnapshotWorkflowEvaluator(EsDailyCanonicalLimits limits,TimeProvider time,TimeSpan groupBudget,int retainedGroups,int retainedClaims)
 {
  if(groupBudget<=TimeSpan.Zero||groupBudget>TimeSpan.FromSeconds(30)||retainedGroups<1||retainedClaims<1)throw new ArgumentOutOfRangeException(nameof(groupBudget));
  this.limits=limits;this.time=time;budget=groupBudget;
  selection=new(time,_=>deadline,limits,retainedGroups,retainedClaims);
  long Now()=>(time.GetUtcNow().UtcTicks-DateTime.UnixEpoch.Ticks)*100;
  workflow=new(sink,Now,limits,"UTC",new EsDailySnapshotMarketPolicy(),selection,new EsDailySnapshotCompositionPolicy(),new EsDailySnapshotRiskPolicy(limits));
 }
 public async Task<HistoricalSnapshotGroupResult> EvaluateGroupAsync(IReadOnlyList<EvaluateEsDailyStrategySnapshotCommand> commands,CancellationToken token=default)
 {
  if(commands.Count!=4||commands.Select(c=>c.Snapshot.Identity.StrategyCode).Distinct().Count()!=4||commands.Select(c=>c.Snapshot.Identity.GroupId).Distinct().Count()!=1)
   throw new InvalidDataException("RESEARCH.FOUR_EXACT_TARGETS_REQUIRED");
  foreach(var command in commands){
   if(!EsDailyContractStructure.IsSupported(command.Schema,"EvaluateEsDailyStrategySnapshotCommand"))throw new InvalidDataException("RESEARCH.COMMAND_SCHEMA_UNSUPPORTED");
   var errors=EsDailyContractStructure.ValidateSnapshot(command.Snapshot,limits);if(!errors.IsEmpty)throw new InvalidDataException(string.Join(";",errors));
   if(command.Snapshot.SnapshotHash!=EsDailySnapshotWire.Hash(command.Snapshot,limits)||string.IsNullOrWhiteSpace(command.InvocationId))throw new InvalidDataException("RESEARCH.SEALED_SNAPSHOT_REQUIRED");
  }
  await serial.WaitAsync(token);try{
   ObjectDisposedException.ThrowIf(disposed,this);while(sink.Results.TryDequeue(out _)){}deadline=time.GetUtcNow()+budget;
   using var bounded=CancellationTokenSource.CreateLinkedTokenSource(token);bounded.CancelAfter(budget+TimeSpan.FromSeconds(1));
   await Task.WhenAll(commands.Select(c=>workflow.EvaluateAsync(c,bounded.Token).AsTask()));
   var results=sink.Results.OrderBy(r=>r.Identity.StrategyCode).ThenBy(r=>r.Operator).ToImmutableArray();
   if(results.Length!=20||workflow.AuditFailureCount!=0)throw new InvalidDataException("RESEARCH.FIVE_ACTUAL_DECISIONS_PER_TARGET_REQUIRED");
   return new(ResearchSnapshotRoutes.SnapshotWorkflowResearchComparison,commands[0].Snapshot.Identity.GroupId,commands.Select(c=>c.Snapshot).ToImmutableArray(),results,false,false);
  }finally{serial.Release();}
 }
 public void Dispose(){disposed=true;selection.Dispose();serial.Dispose();}
}
