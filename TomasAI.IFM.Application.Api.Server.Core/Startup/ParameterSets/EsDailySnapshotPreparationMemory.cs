using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
/// <summary>Bounded immutable publications. Each ready feature family freezes independently for its qualified session.</summary>
public sealed class EsDailySnapshotPreparationMemory
{
 readonly object gate=new();readonly HashSet<(Guid RunId,string Contract,DateOnly Session)> requested=[];
 readonly Dictionary<(Guid RunId,string Contract,DateOnly Session),ImmutableArray<EsDailyAuthorizedSnapshotProjection>> publications=[];
 sealed record RuntimeVersion(long AvailableNs,ImmutableArray<EsDailySnapshotAuxiliaryPublication> Publications);
 ImmutableDictionary<(Guid RunId,string Contract,DateOnly Session),ImmutableArray<RuntimeVersion>> runtimePublications=ImmutableDictionary<(Guid,string,DateOnly),ImmutableArray<RuntimeVersion>>.Empty;
 readonly Dictionary<(Guid RunId,string Contract,DateOnly Session),EsDailyAuthorizedSnapshotProjection> staged=[];
 readonly Dictionary<(Guid RunId,string Contract,DateOnly Session),EsDailyPreparedHistoryPublication> identities=[],guards=[],h2s=[];
 static (Guid RunId,string Contract,DateOnly Session) Key(string contract,DateOnly date)=>(FinancialDecisionStateScope.CurrentRunId,contract,date);
 public void Schedule(string contract,DateOnly date){var key=Key(contract,date);lock(gate)if(requested.Count<64||requested.Contains(key))requested.Add(key);}
 public (string,DateOnly)[] Requests(){var run=FinancialDecisionStateScope.CurrentRunId;lock(gate)return requested.Where(key=>key.RunId==run).Select(key=>(key.Contract,key.Session)).ToArray();}
 public EsDailyAuthorizedSnapshotProjection? Read(string contract,DateOnly date,long cut){var key=Key(contract,date);lock(gate)return publications.TryGetValue(key,out var versions)?versions.LastOrDefault(v=>v.AvailableNs<=cut):null;}
 public ImmutableArray<EsDailyAuthorizedSnapshotProjection> ReadRetained(string contract,DateOnly date,long cut){var key=Key(contract,date);lock(gate)return publications.GetValueOrDefault(key,[]).Where(v=>v.AvailableNs<=cut).ToImmutableArray();}
 /// <summary>Reuses the background-built immutable payloads. Only the small scope envelope is rebound; histories are never traversed, encoded or hashed here.</summary>
 public ImmutableArray<EsDailySnapshotAuxiliaryPublication> ReadRuntimeAuxiliary(EsDailySnapshotCaptureTrigger trigger,string contract,DateOnly date,long cut)
 {
  var key=Key(contract,date);
  {
   if(!Volatile.Read(ref runtimePublications).TryGetValue(key,out var versions))return [];
   var output=ImmutableArray.CreateBuilder<EsDailySnapshotAuxiliaryPublication>();
   foreach(var version in versions)if(version.AvailableNs<=cut)
    foreach(var publication in version.Publications)output.Add(publication with{Namespace=trigger.Namespace,EvaluationScopeId=trigger.EvaluationScopeId});
   return output.ToImmutable();
  }
 }
 public EsDailyAuthorizedSnapshotProjection? ReadStaged(string contract,DateOnly date){var key=Key(contract,date);lock(gate)return staged.GetValueOrDefault(key);}
 /// <summary>After the Run's consumers join, release its cache entries without resetting
 /// resident services or removing the continuing account's default partition.</summary>
 public void RetireRun(Guid runId)
 {
  if(runId==Guid.Empty)throw new ArgumentException("A financial Run identity is required.",nameof(runId));
  lock(gate){requested.RemoveWhere(key=>key.RunId==runId);Remove(publications);Volatile.Write(ref runtimePublications,runtimePublications.RemoveRange(runtimePublications.Keys.Where(key=>key.RunId==runId)));Remove(staged);Remove(identities);Remove(guards);Remove(h2s);}
  void Remove<T>(Dictionary<(Guid RunId,string Contract,DateOnly Session),T> values)
  {foreach(var key in values.Keys.Where(key=>key.RunId==runId).ToArray())values.Remove(key);}
 }
 public void Publish(EsDailyAuthorizedSnapshotProjection value)
 {
  var key=Key(value.Contract,value.Session);
  lock(gate){var versions=publications.GetValueOrDefault(key,[]);if(!publications.ContainsKey(key)&&publications.Count>=64)return;
   if(value.History is {} candidate){
    bool HasGuard(EsDailyPreparedHistoryPublication p)=>p.GuardSessionsComplete==true&&p.Targets.Any(t=>t.Guard is not null);
    bool HasH2(EsDailyPreparedHistoryPublication p)=>p.Targets.Any(t=>t.H2 is{SourceSessionsComplete:true});
    if(!identities.ContainsKey(key)&&(HasGuard(candidate)||HasH2(candidate)))identities[key]=candidate;
    if(identities.TryGetValue(key,out var applied)){
     var a=applied.Key;var b=candidate.Key;
     var compatible=a.Scope==b.Scope&&a.Contract==b.Contract&&a.Session==b.Session&&a.RecipeHash==b.RecipeHash&&a.SourceLineage==b.SourceLineage&&a.CalculatorIdentity==b.CalculatorIdentity&&a.ReferenceHash==b.ReferenceHash;
     bool Same(string? left,string? right,EsDailyPreparedHistoryPublication old)=>left is not null&&right is not null?left==right:old.HistoryBytesHash==candidate.HistoryBytesHash;
     var guardChanged=guards.TryGetValue(key,out var guard)&&(!HasGuard(candidate)||!Same(guard.GuardSourceHash,candidate.GuardSourceHash,guard));
     var h2Changed=h2s.TryGetValue(key,out var h2)&&(!HasH2(candidate)||!Same(h2.H2SourceHash,candidate.H2SourceHash,h2));
     if(compatible){if(guard is null&&HasGuard(candidate))guards[key]=candidate;if(h2 is null&&HasH2(candidate))h2s[key]=candidate;}
     if(!compatible||guardChanged||h2Changed){
      staged[key]=value;string Identity(object input)=>Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input)));
      var correction=new EsDailyStagedPreparationCorrection(applied.HistoryBytesHash,candidate.HistoryBytesHash,value.AvailableNs,compatible?"StagedAwaitingFutureQualifiedSession":"IncompatibleBindingStagedAwaitingQualifiedSession","Fresh qualified-session preparation/activation authority required; no current-session replacement.",Identity(a),Identity(b));
      var targets=value.WorkflowTargets;
      if(!compatible&&targets is not null)targets=targets.ToImmutableDictionary(p=>p.Key,p=>p.Key==EsDailyStrategyCode.MorningBear?p.Value:p.Value with{Configuration=EsDailyField<EsDailyResolvedConfiguration>.Missing("Incompatible preparation recipe/lineage/reference staged for a qualified session; old Ready cannot bind to new configuration.")});
      value=value with{History=compatible?applied:null,WorkflowTargets=targets,Correction=correction,Diagnostic=compatible?"PreparationCorrectionStagedAwaitingQualifiedSession":"IncompatiblePreparationBindingStaged"};
     }
     value=value with{AppliedGuardHistory=compatible?guards.GetValueOrDefault(key):null,AppliedH2History=compatible?h2s.GetValueOrDefault(key):null};
    }
   }
   if(!versions.IsEmpty&&versions[^1].AuthorityHash==value.AuthorityHash&&versions[^1].History?.HistoryBytesHash==value.History?.HistoryBytesHash&&versions[^1].Diagnostic==value.Diagnostic&&versions[^1].Correction?.StagedHistoryHash==value.Correction?.StagedHistoryHash&&versions[^1].Correction?.StagedPreparationIdentity==value.Correction?.StagedPreparationIdentity&&versions[^1].AppliedGuardHistory?.GuardSourceHash==value.AppliedGuardHistory?.GuardSourceHash&&versions[^1].AppliedH2History?.H2SourceHash==value.AppliedH2History?.H2SourceHash&&versions[^1].InstrumentSession?.Value?.RolloverReceipt.Value?.PayloadSha256.Value==value.InstrumentSession?.Value?.RolloverReceipt.Value?.PayloadSha256.Value&&versions[^1].InstrumentSession?.SourceReceipt?.SourceOrdinal.Value?.ExactText==value.InstrumentSession?.SourceReceipt?.SourceOrdinal.Value?.ExactText&&versions[^1].InstrumentSession?.SourceReceipt?.AvailableNs.Value?.ExactText==value.InstrumentSession?.SourceReceipt?.AvailableNs.Value?.ExactText)return;
   var runtime=EsDailySnapshotPreparationProjection.CreateIndependent(value,new("ResidentPrepared","ResidentPrepared",Guid.Empty));
   Volatile.Write(ref runtimePublications,runtimePublications.SetItem(key,runtimePublications.GetValueOrDefault(key,[]).Append(new(value.AvailableNs,runtime)).TakeLast(8).ToImmutableArray()));
   publications[key]=versions.Append(value).TakeLast(8).ToImmutableArray();
  }
 }
}

