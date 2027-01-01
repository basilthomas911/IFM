namespace TomasAI.IFM.Application.Backtesting.CaseScheduling;
public sealed record ReplayRunClockIdentity(Guid RunId,long Generation,Guid WorkerGenerationId,string ClockDomainId)
{
 public void Validate(){if(RunId==Guid.Empty||Generation<1||WorkerGenerationId==Guid.Empty||string.IsNullOrWhiteSpace(ClockDomainId))throw new InvalidDataException("ORDER.CLOCK_IDENTITY_REQUIRED");}
}
public sealed record ReplayDeferredRequirement(string Id,long NotBeforeUtcNs,string[] Prerequisites,bool Financial,string OriginalMessageId);
public sealed record ReplayOrderTrace(long TraceOrdinal,string Event,string Id,string? CausalParent,Guid FrameId,ReplayRootKey? RootKey,long BusinessUtcNs,string? Detail);
public sealed record ReplayPendingObligation(ReplayDeferredRequirement Requirement,string CausalParent,string State);
public sealed record ReplayOrderCut(string Reason,long BusinessUtcNs,string? LastSource,long LastOrdinal,ReplayPendingObligation[] Pending,bool HappyCompletionEligible);
/// <summary>Only an actually admitted dependency in this run can mint this capability. JSON cannot rehydrate it.</summary>
public sealed class ReplayDependencyReceipt
{
 internal ReplayDependencyReceipt(ReplaySchedulingLedger owner,string id,Guid frame)=>(Owner,Id,FrameId)=(owner,id,frame);
 internal ReplaySchedulingLedger Owner{get;}public string Id{get;}public Guid FrameId{get;}
 public ReplayRunClockIdentity Identity=>Owner.Identity;
}
/// <summary>Retained obligations are separate from due-now barrier leases. Yield is never financial/workflow completion.</summary>
public sealed class ReplaySchedulingLedger
{
 readonly object sync=new();readonly int capacity,traceCapacity;
 readonly Dictionary<string,Obligation> obligations=new(StringComparer.Ordinal);readonly HashSet<string> available=new(StringComparer.Ordinal);
 readonly Dictionary<string,ReplayRootKey> sourceHeads=new(StringComparer.Ordinal);
 readonly List<ReplayOrderTrace> trace=[];readonly Dictionary<Guid,string> frames=[];
 ReplayRootKey? current,last;Guid frame;long now;bool cut;Exception? failure;
 public ReplayRunClockIdentity Identity{get;}
 public ReplaySchedulingLedger(ReplayRunClockIdentity identity,int capacity=10000,int traceCapacity=100000){identity.Validate();if(capacity<1||traceCapacity<1)throw new ArgumentOutOfRangeException(nameof(capacity));Identity=identity;this.capacity=capacity;this.traceCapacity=traceCapacity;}
 public ReplayRootKey? CurrentRoot{get{lock(sync)return current;}}
 public ReplayRootKey? LastRoot{get{lock(sync)return last;}}
 public void RequireHealthy(){lock(sync){if(failure is not null)throw new InvalidOperationException("ORDER.DEFERRED_FAILURE",failure);if(cut)throw new InvalidOperationException("ORDER.CUT_ALREADY_CAPTURED");}}
 void Add(string kind,string id,string? parent,ReplayRootKey? key,string? detail=null){if(trace.Count>=traceCapacity)throw new InvalidOperationException("ORDER.TRACE_CAPACITY");trace.Add(new(trace.Count+1,kind,id,parent,frame,key,now,detail));}
 public void Begin(ReplayRootKey key,Guid frameId,long? observedBusinessUtcNs=null)
 {lock(sync){RequireHealthy();key.Validate();if(current is not null||frameId==Guid.Empty||frames.ContainsKey(frameId)||last is not null&&key.CompareTo(last)<0||sourceHeads.TryGetValue(key.SourceId,out var head)&&(key.RecordOrdinal<=head.RecordOrdinal||key.SourceSequence<head.SourceSequence))throw new InvalidOperationException("ORDER.ROOT_ADMISSION_CONFLICT");var business=observedBusinessUtcNs??key.AvailableAtUtcNs;if(business<key.AvailableAtUtcNs||business-key.AvailableAtUtcNs>=100)throw new InvalidOperationException("ORDER.BUSINESS_CLOCK_NOT_NORMAL_SOURCE_CONVERSION");sourceHeads[key.SourceId]=key;current=key;frame=frameId;now=business;frames.Add(frameId,key.RootId);Add("RootAdmitted",key.RootId,null,key);}}
 public void InputApplied(){lock(sync){if(current is null)throw new InvalidOperationException("ORDER.NO_ACTIVE_ROOT");available.Add("input:"+current.SourceId+"#"+current.RecordOrdinal);Add("InputApplied",current.RootId,null,current);}}
 public void Causal(string eventName,string id,string parent,ReplayRootKey? causalKey=null){lock(sync){if(current is null)throw new InvalidOperationException("ORDER.NO_ACTIVE_ROOT");Add(eventName,id,parent,causalKey??current);}}
 public void CompleteRoot(){lock(sync){RequireHealthy();if(current is null)throw new InvalidOperationException("ORDER.NO_ACTIVE_ROOT");last=current;Add("RootCompleted",current.RootId,null,current);current=null;}}
 public string ParentForFrame(Guid originalFrame){lock(sync)return frames.TryGetValue(originalFrame,out var id)?id:throw new InvalidOperationException("ORDER.UNADMITTED_PARENT_FRAME");}
 public void Register(ReplayDeferredRequirement requirement,Guid originalFrame)
 {
  lock(sync)
  {
   RequireHealthy();if(current is null||obligations.Count>=capacity||string.IsNullOrWhiteSpace(requirement.Id)||requirement.Id.Length>256||requirement.NotBeforeUtcNs<0||requirement.Prerequisites is not{Length:>0 and <=128}||requirement.Prerequisites.Distinct(StringComparer.Ordinal).Count()!=requirement.Prerequisites.Length||requirement.Prerequisites.Any(p=>string.IsNullOrWhiteSpace(p)||!p.StartsWith("input:",StringComparison.Ordinal)&&!p.StartsWith("deferred:",StringComparison.Ordinal))||string.IsNullOrWhiteSpace(requirement.OriginalMessageId)||obligations.ContainsKey(requirement.Id))throw new InvalidDataException("ORDER.DEFERRED_DECLARATION_INVALID");
   requirement=requirement with{Prerequisites=requirement.Prerequisites.ToArray()};var value=new Obligation(requirement,ParentForFrame(originalFrame));obligations.Add(requirement.Id,value);
   try{CheckCycles();}catch{obligations.Remove(requirement.Id);throw;}
   Add("DeferredYielded",requirement.Id,value.Parent,current,"Unfinished; original message identity retained");
  }
 }
 void CheckCycles()
 {
  var visited=new HashSet<string>(StringComparer.Ordinal);var active=new HashSet<string>(StringComparer.Ordinal);
  void Visit(string id){if(active.Contains(id))throw new InvalidDataException("ORDER.DEFERRED_DEPENDENCY_CYCLE");if(!visited.Add(id))return;active.Add(id);foreach(var p in obligations[id].Requirement.Prerequisites.Where(p=>p.StartsWith("deferred:",StringComparison.Ordinal)).Select(p=>p[9..]))if(obligations.ContainsKey(p))Visit(p);active.Remove(id);}
  foreach(var id in obligations.Keys)Visit(id);
 }
 public string[] Ready(long businessNs){lock(sync){RequireHealthy();return obligations.Values.Where(o=>o.State=="Yielded"&&o.Requirement.NotBeforeUtcNs<=businessNs&&o.Requirement.Prerequisites.All(available.Contains)).Select(o=>o.Requirement.Id).ToArray();}}
 public ReplayDependencyReceipt Admit(string id,Guid admittedFrame,long businessNs)
 {lock(sync){RequireHealthy();if(current is null||frame!=admittedFrame||!Ready(businessNs).Contains(id,StringComparer.Ordinal))throw new InvalidOperationException("ORDER.DEPENDENCY_NOT_ADMITTED");var o=obligations[id];o.State="Admitted";Add("DeferredAdmitted",id,o.Parent,current);return new(this,id,frame);}}
 public void Require(ReplayDependencyReceipt receipt,string id,Guid admittedFrame)
 {lock(sync){RequireHealthy();if(!ReferenceEquals(receipt.Owner,this)||receipt.Id!=id||receipt.FrameId!=frame||frame!=admittedFrame||current is null||!obligations.TryGetValue(id,out var o)||o.State!="Admitted")throw new InvalidOperationException("ORDER.FOREIGN_OR_EXPIRED_DEPENDENCY_RECEIPT");}}
 public void Complete(ReplayDependencyReceipt receipt)
 {lock(sync){Require(receipt,receipt.Id,frame);var o=obligations[receipt.Id];o.State="Completed";available.Add("deferred:"+receipt.Id);Add("DeferredCompleted",receipt.Id,o.Parent,current);}}
 public void Reject(string id){lock(sync){var o=obligations[id];if(o.State!="Yielded")throw new InvalidOperationException("ORDER.DEFERRED_ALREADY_ADMITTED");o.State="RejectedBeforeAdmission";Add("DeferredRejected",id,o.Parent,current);}}
 public void Fail(string id,Exception error){lock(sync){obligations[id].State="FailedUnfinished";failure=error;Add("DeferredFailed",id,obligations[id].Parent,current,error.GetType().Name);}}
 public ReplayPendingObligation[] Pending(){lock(sync)return obligations.Values.Where(o=>o.State is not("Completed" or "RejectedBeforeAdmission")).Select(o=>new ReplayPendingObligation(o.Requirement with{Prerequisites=o.Requirement.Prerequisites.ToArray()},o.Parent,o.State)).ToArray();}
 public ReplayOrderCut CaptureCut(string reason,long businessNs)
 {lock(sync){if(cut||reason is not("EOF" or "Stop" or "ExclusiveEnd" or "Failure")||businessNs<now)throw new InvalidOperationException("ORDER.INVALID_FINAL_CUT");cut=true;var pending=Pending();Add("FinalCut",reason,null,current,pending.Length+" unfinished obligations");return new(reason,businessNs,last?.SourceId,last?.RecordOrdinal??0,pending,reason is "EOF" or "ExclusiveEnd"&&pending.Length==0&&current is null&&failure is null);}}
 public ReplayOrderTrace[] Snapshot(){lock(sync)return trace.ToArray();}
 sealed class Obligation(ReplayDeferredRequirement requirement,string parent){public ReplayDeferredRequirement Requirement=>requirement;public string Parent=>parent;public string State="Yielded";}
}
