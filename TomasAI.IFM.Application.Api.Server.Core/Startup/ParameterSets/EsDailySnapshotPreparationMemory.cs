using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
/// <summary>Bounded immutable publications. Each ready feature family freezes independently for its qualified session.</summary>
public sealed class EsDailySnapshotPreparationMemory
{
 readonly object gate=new();readonly HashSet<(string,DateOnly)> requested=[];
 readonly Dictionary<(string,DateOnly),ImmutableArray<EsDailyAuthorizedSnapshotProjection>> publications=[];
 readonly Dictionary<(string,DateOnly),EsDailyAuthorizedSnapshotProjection> staged=[];
 readonly Dictionary<(string,DateOnly),EsDailyPreparedHistoryPublication> identities=[],guards=[],h2s=[];
 public void Schedule(string contract,DateOnly date){lock(gate)if(requested.Count<64||requested.Contains((contract,date)))requested.Add((contract,date));}
 public (string,DateOnly)[] Requests(){lock(gate)return requested.ToArray();}
 public EsDailyAuthorizedSnapshotProjection? Read(string contract,DateOnly date,long cut){lock(gate)return publications.TryGetValue((contract,date),out var versions)?versions.LastOrDefault(v=>v.AvailableNs<=cut):null;}
 public ImmutableArray<EsDailyAuthorizedSnapshotProjection> ReadRetained(string contract,DateOnly date,long cut){lock(gate)return publications.GetValueOrDefault((contract,date),[]).Where(v=>v.AvailableNs<=cut).ToImmutableArray();}
 public EsDailyAuthorizedSnapshotProjection? ReadStaged(string contract,DateOnly date){lock(gate)return staged.GetValueOrDefault((contract,date));}
 public void Publish(EsDailyAuthorizedSnapshotProjection value)
 {
  lock(gate){var key=(value.Contract,value.Session);var versions=publications.GetValueOrDefault(key,[]);if(!publications.ContainsKey(key)&&publications.Count>=64)return;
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
   publications[key]=versions.Append(value).TakeLast(8).ToImmutableArray();
  }
 }
}

