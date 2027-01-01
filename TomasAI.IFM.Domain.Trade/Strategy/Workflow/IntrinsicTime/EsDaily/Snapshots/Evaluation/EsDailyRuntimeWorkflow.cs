using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using static TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailySnapshotEconomicRules;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;

/// <summary>One synchronous four-target evaluation over shared business cores. No wire codec, content hash, I/O or financial executor.</summary>
public sealed partial class EsDailyRuntimeWorkflow
{
 readonly EsDailyRuntimePreparedPolicies policies;readonly Func<long> now;readonly string physicalClockDomain;readonly int maximumClaims;int active;
 readonly Dictionary<EsDailyRuntimeOpportunityKey,EsDailyRuntimeConsumption> claims=[];
 readonly EsDailySnapshotMarketPolicy market=new();readonly EsDailySnapshotCompositionPolicy composition=new();readonly EsDailySnapshotRiskPolicy risk=new(new(128,1048576,100000));
 public EsDailyRuntimeWorkflow(EsDailyRuntimePreparedPolicies preparedPolicies,Func<long>? physicalClockNs=null,int maximumClaims=256):this(preparedPolicies,physicalClockNs,maximumClaims,"PhysicalUtc"){}
 public EsDailyRuntimeWorkflow(EsDailyRuntimePreparedPolicies preparedPolicies,Func<long>? physicalClockNs,int maximumClaims,string physicalClockDomain)
 {ArgumentException.ThrowIfNullOrWhiteSpace(physicalClockDomain);this.physicalClockDomain=physicalClockDomain;ArgumentNullException.ThrowIfNull(preparedPolicies);if(maximumClaims<1)throw new ArgumentOutOfRangeException(nameof(maximumClaims));policies=preparedPolicies;now=physicalClockNs??(()=>checked((DateTimeOffset.UtcNow.UtcTicks-DateTime.UnixEpoch.Ticks)*100));this.maximumClaims=maximumClaims;}
 /// <summary>Called by the actual financial owner before this group's evaluation; opportunity claims remain owned by this workflow.</summary>
 public void RefreshCapturedFinancialAuthority(EsDailyRuntimeGroup group)
 {
  EsDailyRuntimeHotPathScope.RequireBoundary("Runtime.FinancialAuthorityRefresh");
  if(!ReferenceEquals(group.Prepared,policies.Context))throw new InvalidOperationException("ES_DAILY.RUNTIME_PREPARATION_OWNER_CONFLICT");
  if(Interlocked.CompareExchange(ref active,1,0)!=0)throw new InvalidOperationException("ES_DAILY.RUNTIME_CONCURRENT_TRIGGER");
  try{policies.RefreshCapturedFinancialAuthority(group.Snapshots.Select(s=>s.Facts));}finally{Volatile.Write(ref active,0);}
 }
 public EsDailyRuntimeGroupResult Evaluate(EsDailyRuntimeGroup group,CancellationToken cancellationToken=default)
 {
  using var computation=EsDailyRuntimeHotPathScope.Enter();
  if(!ReferenceEquals(group.Prepared,policies.Context))throw new InvalidOperationException("ES_DAILY.RUNTIME_PREPARATION_OWNER_CONFLICT");
  if(Interlocked.CompareExchange(ref active,1,0)!=0)throw new InvalidOperationException("ES_DAILY.RUNTIME_CONCURRENT_TRIGGER");
  try{
   if(!group.TryEvaluate())throw new InvalidOperationException("ES_DAILY.RUNTIME_DUPLICATE_EVALUATION");
   var contexts=new EsDailyRuntimeBusinessContext[4];var results=new List<EsDailyRuntimeDecision>[4];var all=ImmutableArray.CreateBuilder<EsDailyRuntimeDecision>(20);
   if(group.Snapshots.IsEmpty)return new(group,[],4096);
   var indices=group.Snapshots.Select(h=>(int)h.Strategy).ToArray();
   foreach(var handle in group.Snapshots){var index=(int)handle.Strategy;contexts[index]=new(handle,policies);results[index]=new(5);}
   for(var stage=EsDailyOperator.RegimeDiscovery;stage<=EsDailyOperator.MarketCondition;stage++)
    foreach(var i in indices){cancellationToken.ThrowIfCancellationRequested();var context=contexts[i];var prior=results[i];if(prior.Count>0&&!Continues(prior[^1]))continue;var decision=stage==EsDailyOperator.MarketCondition&&group.Routing?.Purpose==TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyRoutePurpose.ManageExisting?ManagementNoAction(context,prior):EvaluateStage(context,stage,prior);prior.Add(decision);all.Add(decision);}
   // Closed targets still contribute their actual earlier decision to group participation,
   // but they never execute Selection or receive a manufactured downstream decision.
   if(indices.Any(i=>Positive(results[i]))){
    var selection=Select(group,contexts,results,cancellationToken);
    foreach(var i in indices)if(selection[i] is{} decision){results[i].Add(decision);contexts[i].Selection=decision;all.Add(decision);}
   }
   for(var stage=EsDailyOperator.OrderComposition;stage<=EsDailyOperator.RiskManagement;stage++)
    foreach(var i in indices){cancellationToken.ThrowIfCancellationRequested();if(!Continues(results[i][^1]))continue;var decision=EvaluateStage(contexts[i],stage,results[i]);results[i].Add(decision);if(stage==EsDailyOperator.OrderComposition)contexts[i].Composition=decision;all.Add(decision);}
   var decisions=all.ToImmutable();return new(group,decisions,Reserve(group,decisions));
  }finally{Volatile.Write(ref active,0);}
 }
 static bool Continues(EsDailyRuntimeDecision result)=>EsDailyProcessedDecisionSequence.Continues(result.Operator,result.ExecutionStatus,result.BusinessDecision);
 public EsDailyRuntimeDecision AssessComposition(EsDailyRuntimeSnapshotHandle snapshot,EsDailyRuntimeDecision actualSelection)
 {using var computation=EsDailyRuntimeHotPathScope.Enter();if(!ReferenceEquals(snapshot.Prepared,policies.Context))throw new InvalidOperationException("ES_DAILY.RUNTIME_PREPARATION_OWNER_CONFLICT");var context=new EsDailyRuntimeBusinessContext(snapshot,policies){Selection=actualSelection};return EvaluateStage(context,EsDailyOperator.OrderComposition,[actualSelection]);}
 public EsDailyRuntimeDecision AssessRisk(EsDailyRuntimeSnapshotHandle snapshot,EsDailyRuntimeDecision actualComposition)
 {using var computation=EsDailyRuntimeHotPathScope.Enter();if(!ReferenceEquals(snapshot.Prepared,policies.Context))throw new InvalidOperationException("ES_DAILY.RUNTIME_PREPARATION_OWNER_CONFLICT");var context=new EsDailyRuntimeBusinessContext(snapshot,policies){Composition=actualComposition};return EvaluateStage(context,EsDailyOperator.RiskManagement,[actualComposition]);}
}

