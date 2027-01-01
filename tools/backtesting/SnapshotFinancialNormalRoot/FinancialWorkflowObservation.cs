using System.Collections.Immutable;
using System.Text.Json;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialNormalRoot;

public sealed record FinancialObservedWorkflowFacts(string GroupId,ImmutableArray<EsDailyStrategySnapshot> Snapshots,
 ImmutableArray<EsDailyOperatorResult> Results,ImmutableArray<string> Diagnostics);
/// <summary>One bounded group of actual recording calls. Never supplies or replaces a decision.</summary>
internal sealed class FinancialWorkflowObservation
{
 readonly object gate=new();string? group;HashSet<string> expected=[];
 readonly Dictionary<string,EsDailyStrategySnapshot> snapshots=new(StringComparer.Ordinal);
 readonly Dictionary<(string,EsDailyOperator),EsDailyOperatorResult> results=[];readonly List<string> diagnostics=[];
 internal void Begin(ImmutableArray<EsDailyStrategySnapshot> targets)
 {
  lock(gate){if(group is not null)throw new InvalidOperationException("FINANCIAL.OBSERVATION.GROUP_ALREADY_ACTIVE");
   if(targets.Length!=4||targets.Select(x=>x.Identity.EvaluationId).Distinct(StringComparer.Ordinal).Count()!=4||targets.Select(x=>x.Identity.GroupId).Distinct(StringComparer.Ordinal).Count()!=1)throw new InvalidDataException("FINANCIAL.OBSERVATION.FOUR_TARGET_GROUP_REQUIRED");
   expected=targets.Select(x=>x.Identity.EvaluationId).ToHashSet(StringComparer.Ordinal);group=targets[0].Identity.GroupId;snapshots.Clear();results.Clear();diagnostics.Clear();}
 }
 void Note(string code){if(diagnostics.Count<32)diagnostics.Add(code);}
 internal void Snapshot(EsDailyStrategySnapshot value)
 {lock(gate){if(group is null)return;if(!expected.Contains(value.Identity.EvaluationId)||value.Identity.GroupId!=group){Note("ForeignSnapshotRecordingCall");return;}if(!snapshots.TryAdd(value.Identity.EvaluationId,value))Note("RepeatedSnapshotRecordingCall");}}
 internal void Result(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult value)
 {lock(gate){if(group is null)return;if(!expected.Contains(snapshot.Identity.EvaluationId)||snapshot.Identity.GroupId!=group||value.Identity!=snapshot.Identity){Note("ForeignResultRecordingCall");return;}if(!Enum.IsDefined(value.Operator)){Note("UnknownOperatorRecordingCall");return;}if(results.Count>=20&&!results.ContainsKey((snapshot.Identity.EvaluationId,value.Operator))){Note("ResultRecordingBound");return;}if(!results.TryAdd((snapshot.Identity.EvaluationId,value.Operator),value))Note("RepeatedResultRecordingCall");}}
 internal FinancialObservedWorkflowFacts Complete()
 {lock(gate){if(group is null)throw new InvalidOperationException("FINANCIAL.OBSERVATION.NO_ACTIVE_GROUP");var observed=new FinancialObservedWorkflowFacts(group,snapshots.Values.OrderBy(x=>x.Identity.StrategyCode).ToImmutableArray(),results.Values.OrderBy(x=>x.Identity.StrategyCode).ThenBy(x=>x.Operator).ToImmutableArray(),diagnostics.ToImmutableArray());group=null;expected.Clear();snapshots.Clear();results.Clear();diagnostics.Clear();return observed;}}
 internal void Abandon(){lock(gate){group=null;expected.Clear();snapshots.Clear();results.Clear();diagnostics.Clear();}}
 internal static byte[] Encode(object value,int maximumBytes)
 {if(maximumBytes is <1 or >33554432)throw new InvalidDataException("FINANCIAL.OBSERVATION.EXPLICIT_BYTE_BOUND_REQUIRED");using var output=new LimitedMemory(maximumBytes);JsonSerializer.Serialize(output,value,EsDailySnapshotJson.CreateOptions());return output.ToArray();}
 sealed class LimitedMemory(int maximum):MemoryStream
 {void Require(int count){if(count>maximum-Position)throw new InvalidDataException("FINANCIAL.OBSERVATION.RECEIPT_BYTE_BOUND");}public override void Write(byte[] b,int offset,int count){Require(count);base.Write(b,offset,count);}public override void Write(ReadOnlySpan<byte> b){Require(b.Length);base.Write(b);}}
}

public sealed partial class FinancialRootFacade
{
 async Task WriteActualWorkflowObservationAsync(Guid frame,string invocationId,object consumer,
  FinancialCausalAuditSink audit,FinancialObservedWorkflowFacts facts,FinancialInMemoryDispatchReceipt measured,CancellationToken token,bool auditDrainPerformed=false)
 {
  // This diagnostic never gates the next real broker quote on audit projection.
  // The next group, native source-frame boundary and final shutdown retain their drains.
  token.ThrowIfCancellationRequested();
  object? Describe(object? value)=>value is null?null:new{Type=value.GetType().FullName,Assembly=value.GetType().Assembly.GetName().Name,ModuleVersionId=value.GetType().Assembly.ManifestModule.ModuleVersionId};
  var registered=provider.GetRequiredService<IEsDailySnapshotDecisionSink>();
  var dependencies=consumer.GetType().GetFields(BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)
   .Where(f=>f.FieldType.Name is "IEsDailySnapshotDecisionSink" or "IEsDailySnapshotSelectionBinding" or "IEsDailySnapshotPostDecisionHandoff")
   .Select(f=>new{Field=f.Name,ServiceType=f.FieldType.FullName,Actual=Describe(f.GetValue(consumer)),MatchesRegisteredInstance=ReferenceEquals(f.GetValue(consumer),provider.GetService(f.FieldType))}).ToArray();
  var evaluationIds=facts.Snapshots.Select(s=>s.Identity.EvaluationId).ToHashSet(StringComparer.Ordinal);
  var handoffs=ReadActualSnapshotOpeningReceipts().Where(r=>evaluationIds.Contains(r.EvaluationId)).ToArray();
  var value=new{Contract="FinancialActualWorkflowObservation.v1",Subject=invocation.Subject,ActualFrameId=frame,InvocationId=invocationId,
   OriginalBusinessNs=clock.GetTimestamp(),PhysicalRecordedUtc=owner.PhysicalTime.GetUtcNow(),Facts=facts,
   ActualBindings=new{Consumer=Describe(consumer),RegisteredAuditSink=Describe(registered),ObservedAuditSink=Describe(audit),SameAuditInstance=ReferenceEquals(registered,audit),ConsumerDependencies=dependencies},
   AuditStatus=audit.Status,AuditDrainPerformed=auditDrainPerformed,AuditDrainBoundary=FinancialTypedAuditHandoffBoundary.DescribeBoundary(auditDrainPerformed),AuditDrainFailure=(string?)null,WorkflowAuditFailureCount=consumer is FinancialTypedSnapshotBridge typed?typed.AuditFailureCount:(consumer as EsDailySnapshotWorkflow)?.AuditFailureCount,
   TypedStrategyEvaluation=consumer is FinancialTypedSnapshotBridge,TypedEvaluationCount=(consumer as FinancialTypedSnapshotBridge)?.EvaluationCount,WireMaterializationBoundary=consumer is FinancialTypedSnapshotBridge?"AfterPureTypedEvaluationBeforeDurableAuditAndHandoff":null,
   WorkflowAuditFailures=(consumer as EsDailySnapshotWorkflow)?.AuditFailures,OpeningHandoffReceipts=handoffs,
   SharedWorkflowPhysicalElapsed=measured.PhysicalElapsed,SharedWorkflowAllocatedBytes=measured.ProcessAllocatedBytesDelta,
   ObserverFileWorkIncludedInSharedWorkflowMeasurement=false,ExpectedOutputsSupplied=false,StrategyReplayPerformed=false};
  var maximum=profile.Manifest.TransportLimits?.MaximumCaseBytes??throw new InvalidDataException("FINANCIAL.OBSERVATION.DECLARED_BYTE_BOUND_REQUIRED");
  var directory=Path.Combine(invocation.Worker.MutableDirectory,"actual-workflow-observations");
  var path=WorkerV2Files.Within(invocation.Worker.MutableDirectory,Path.Combine(directory,frame.ToString("N")+".json"));
  await owner.RunIoAsync(async ct=>{Directory.CreateDirectory(directory);await FinancialWorkflowObservationFile.WriteAsync(path,value,checked((int)maximum),ct).ConfigureAwait(false);return true;},token).ConfigureAwait(false);
 }
}
