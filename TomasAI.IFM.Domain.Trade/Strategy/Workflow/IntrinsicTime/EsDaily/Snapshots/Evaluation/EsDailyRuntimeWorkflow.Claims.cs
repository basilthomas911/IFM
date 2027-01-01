using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using static TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailySnapshotEconomicRules;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
public sealed partial class EsDailyRuntimeWorkflow
{
 /// <summary>Reads this serialized workflow owner's existing immutable claim, without creating or resetting it.</summary>
 public EsDailyRuntimeConsumption? ReadClaim(EsDailyRuntimeOpportunityKey key)
 {
  if(Interlocked.CompareExchange(ref active,1,0)!=0)throw new InvalidOperationException("ES_DAILY.RUNTIME_CONCURRENT_CLAIM_READ");
  try{return claims.GetValueOrDefault(key);}finally{Volatile.Write(ref active,0);}
 }
 EsDailyRuntimeConsumption Mark(EsDailyRuntimeOpportunityKey key,string disposition,TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture.EsDailySnapshotCaptureTrigger trigger)
 {
  if(claims.TryGetValue(key,out var previous))return previous with{Disposition="Already"+previous.Disposition};
  if(claims.Count>=maximumClaims)return new(key.Strategy,"CapacityUnavailable",key,Guid.Empty,0);
  var value=new EsDailyRuntimeConsumption(key.Strategy,disposition,key,Guid.NewGuid(),now(),trigger);claims.Add(key,value);return value;
 }
 static EsDailyRuntimeOpportunityKey? Opportunity(EsDailyRuntimeBusinessContext context)
 {
  var s=context.Snapshot.Facts;
  try{var wave=Wave(s);var dc=Read(wave.Dc,"Wave.Dc");var session=Read(s.InstrumentSession,"InstrumentSession");var epoch=Read(Read(s.ObservationCut,"ObservationCut").SourceEpoch,"ObservationCut.SourceEpoch");return new(context.Snapshot.Group.Trigger.Namespace,context.Snapshot.Group.Trigger.EvaluationScopeId,context.Snapshot.Strategy,Read(session.Contract,"InstrumentSession.Contract"),Read(session.ValueDate,"InstrumentSession.ValueDate"),epoch,Read(wave.ClockId,"Wave.ClockId"),Read(wave.Direction,"Wave.Direction"),context.EconomicInt(dc.SourceOrdinal,"Wave.Dc.SourceOrdinal"));}
  catch(Missing){return null;}
 }
 static bool ContextConflict(EsDailyRuntimeGroup group)
 {
  var seen=new object?[6];
  static object? Value<T>(EsDailyField<T>? f)where T:class=>f is{Status:EsDailyFieldStatus.Present,Value:not null}?f.Value:null;
  foreach(var handle in group.Snapshots){var s=handle.Facts;object?[] current=[Value(s.ObservationCut.Value?.SourceEpoch),Value(s.ObservationCut.Value?.SourceOrdinal),Value(s.ObservationCut.Value?.SignalCreatedNs),Value(s.InstrumentSession.Value?.Contract),Value(s.InstrumentSession.Value?.ValueDate),null];for(var i=0;i<5;i++){if(current[i] is null)continue;if(seen[i] is not null&&!Equals(seen[i],current[i]))return true;seen[i]??=current[i];}}
  return false;
 }
}

