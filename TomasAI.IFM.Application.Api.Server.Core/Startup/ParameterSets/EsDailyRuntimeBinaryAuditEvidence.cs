using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
/// <summary>Cold projection of actual typed facts, never the legacy JSON/hash exporter.</summary>
public static class EsDailyRuntimeBinaryAuditEvidence
{
 public static ImmutableArray<EsDailyBinaryAuditEvaluation> Capture(EsDailyRuntimeGroupResult runtime)
 {
  EsDailyRuntimeHotPathScope.RequireBoundary("Runtime.BinaryAudit");
  if(runtime.Group.Routing is{IsSelected:false} routing){
   if(!routing.IsSelected&&routing.Kind==TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyRouteKind.None)return [];
   if(runtime.SnapshotCount!=0||runtime.DecisionCount!=0)throw new InvalidDataException("Routing exception cannot contain fake workflow facts.");
   var observation=TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyRoutingObservation.Capture(runtime.Group.GroupId,runtime.Group.Trigger,routing);
   return [new(null,[],new("Routing",routing.Kind==TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyRouteKind.Error?"StrategyError":"NoTrade","NotEvaluated","Complete","Unknown","NotObserved",routing.Description,true,[])){RuntimeGroupId=runtime.Group.GroupId,Routing=observation}];
  }
  var extensions=ImmutableDictionary<string,EsDailyCanonicalValue>.Empty;
  if(runtime.Group.PreparedSourceAudit is EsDailyTypedPreparedOriginAudit prepared)extensions=extensions.Add(prepared.ExtensionKey,prepared.MaterializeValue());
  else if(runtime.Group.PreparedSourceAudit is not null)throw new InvalidDataException("Unknown prepared audit descriptor.");
  if(runtime.Group.SourceAudit is{} source){
   if(source.ExtensionKey!=EsDailyNativeMilestonePublication.Version||source.GetType().GetProperty("Observation")?.GetValue(source) is not EsDailyNativeMilestoneObservation observation)throw new InvalidDataException("Unknown native audit descriptor.");
   extensions=extensions.Add(source.ExtensionKey,Value(new{observation.SourceKind,observation.TechnicalIdentity,observation.TriggerId,observation.SourceEpoch,observation.OriginalRow,observation.EventNs,observation.CoveredByActualIti,observation.OriginalPrefixComplete,Milestones=observation.Milestones.Select(m=>new{m.Kind,m.DcOrdinal,m.Source.Ordinal,m.Source.EventNs,Price=m.Source.Price.ToString(CultureInfo.InvariantCulture),PriceNumericType="Decimal"}).ToArray()}));
  }
  if(runtime.Group.Routing is{} selectedRoute)extensions=extensions.Add("ES.Daily.StrategyRouting.v1",Value(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyRoutingObservation.Capture(runtime.Group.GroupId,runtime.Group.Trigger,selectedRoute)));
  var buckets=new Dictionary<EsDailyRuntimeSnapshotHandle,ImmutableArray<EsDailyOperatorResult>.Builder>(ReferenceEqualityComparer.Instance);
  foreach(var handle in runtime.Group.Snapshots)buckets.Add(handle,ImmutableArray.CreateBuilder<EsDailyOperatorResult>());
  foreach(var decision in runtime.Decisions){if(!buckets.TryGetValue(decision.Snapshot,out var bucket))throw new InvalidDataException("Foreign runtime audit decision.");bucket.Add(Decision(decision,Identity(decision.Snapshot)));}
  var output=ImmutableArray.CreateBuilder<EsDailyBinaryAuditEvaluation>(runtime.SnapshotCount);
  foreach(var handle in runtime.Group.Snapshots){
   var id=handle.Identity;var facts=handle.Facts;
   var identity=Identity(handle);
   var snapshot=facts with{Identity=identity,SnapshotHash=null,Extensions=facts.Extensions.SetItems(extensions)};
   var prefix=buckets[handle].ToImmutable();if(prefix.IsDefaultOrEmpty||!EsDailyProcessedDecisionSequence.Valid(prefix))throw new InvalidDataException("Actual terminal processed prefix required.");
   var handoff=prefix[^1].Operator==EsDailyOperator.RiskManagement&&prefix[^1].BusinessDecision==EsDailyBusinessDecision.RiskApproved?runtime.FinancialHandoff:null;
   output.Add(new(snapshot,prefix,Aggregate(prefix,handoff),FinancialHandoff:handoff){RuntimeSnapshotId=id.SnapshotId,RuntimeGroupId=id.GroupId});
  }
  return output.MoveToImmutable();
 }
 static EsDailyIdentity Identity(EsDailyRuntimeSnapshotHandle handle)=>handle.Facts.Identity with{EvaluationId=handle.Identity.EvaluationId.ToString("D"),SnapshotId=handle.Identity.SnapshotId.ToString("D"),GroupId=handle.Identity.GroupId.ToString("D")};
 static EsDailyOperatorResult Decision(EsDailyRuntimeDecision source,EsDailyIdentity identity)
 {
  var checks=source.Checks.Select(c=>new EsDailyCheck(c.RuleCode,c.State,c.Explanation,Value(c.Actual),Value(c.Required),c.MissingFields.IsDefault?[]:c.MissingFields)).ToImmutableArray();
  if(source.Payload is{} payload)checks=checks.Add(new("Runtime.TypedPayload.v1","Captured","Actual typed computation evidence; financial authority is recorded independently by the financial owner.",Payload(payload),new EsDailyCanonicalValue.String(payload.GetType().Name),[]));
  var result=new EsDailyOperatorResult(){DecisionId=source.DecisionId.ToString("D"),Identity=identity,SnapshotHash="",Operator=source.Operator,ExecutionStatus=source.ExecutionStatus,BusinessDecision=source.BusinessDecision,RecordingIdentity=EsDailyRecordingIdentity.Actor,EvaluatorVersion=source.EvaluatorVersion,ReasonCode=source.ReasonCode,Explanation=source.Explanation,Checks=checks,PreviousResults=source.Previous.Select(p=>new EsDailyResultReference(p.DecisionId.ToString("D"),"",p.Operator)).ToImmutableArray(),StartedNs=Ns(source.StartedNs),FinishedNs=Ns(source.FinishedNs),EvaluatedNs=Ns(source.EvaluatedNs),ClockDomain=source.ClockDomain,IncidentCategory=source.IncidentCategory};
  if(source.Payload is EsDailyRuntimeSelectionPayload selection){var group=Selection(selection.Evidence);result=result with{GroupEvidence=group,CandidateAssessment=group.Assessments.Single(a=>a.Identity.StrategyCode==source.Snapshot.Strategy)};}
  return result;
 }
 static EsDailySelectionGroupEvidence Selection(EsDailyRuntimeSelectionGroup source)
 {
  var assessments=source.Assessments.Select(p=>{
   var identity=Identity(p.Snapshot);var checks=p.Checks.Select(c=>new EsDailyCheck(c.RuleCode,c.State,c.Explanation,Value(c.Actual),Value(c.Required),c.MissingFields.IsDefault?[]:c.MissingFields)).ToImmutableArray();
   if(p.NativeEntry is{} n)checks=checks.Add(new("Runtime.SelectedNativeEntry.v1","Captured","Actual native entry used by selection.",Value(n),new EsDailyCanonicalValue.String("ActualSameOrdinalNativeEntry"),[]));
   var proof=p.ExclusionProof is{} d?EsDailyField<EsDailySourceReceipt>.Present(new(){EventId=EsDailyField<string>.Present(d.DecisionId.ToString("D"))}):new EsDailyField<EsDailySourceReceipt>();
   return new EsDailySelectionCandidateAssessment(new("SelectionCandidateAssessment",EncodingVersion:"EsDaily.BinaryAudit.MessagePack.v1"),identity.EvaluationId+":candidate","",identity,"",p.Participation,p.ReasonCode,p.Explanation,checks,p.Upstream.Select(d=>new EsDailyResultReference(d.DecisionId.ToString("D"),"",d.Operator)).ToImmutableArray(),proof,p.Snapshot.Facts.PriorContext.Value??new());
  }).ToImmutableArray();
  var trigger=source.Group.Trigger;
  return new(){GroupId=source.Group.GroupId.ToString("D"),ContentHash="",Namespace=trigger.Namespace,EvaluationScopeId=trigger.EvaluationScopeId,OriginalTriggerId=trigger.OriginalTriggerId,Assessments=assessments,Eligible=source.Eligible,Unknown=source.Unknown,ProposedWinner=source.ProposedWinner,FinalSelected=source.Selected,OutcomeCode=source.OutcomeCode,DeadlineNs=Ns(source.DeadlineNs),ConsumptionOutcomes=source.Consumption.Select(c=>new EsDailyConsumptionOutcome(c.Strategy,c.Key.ToString(),c.Disposition,EsDailyField<EsDailySourceReceipt>.Present(new(){EventId=EsDailyField<string>.Present(c.ReceiptId.ToString("D"))}))).ToImmutableArray()};
 }
 static EsDailyCanonicalValue Payload(IEsDailyRuntimeDecisionPayload payload)=>payload switch{
  EsDailyRuntimeSelectionPayload s=>Value(new{s.PolicyId,s.Selected,s.Consumed,s.ValidUntilNs,s.Entry,s.OutcomeCode,Evidence=new{GroupId=s.Evidence.Group.GroupId,s.Evidence.Eligible,s.Evidence.Unknown,s.Evidence.ProposedWinner,s.Evidence.Selected,s.Evidence.OutcomeCode,s.Evidence.DeadlineNs,Assessments=s.Evidence.Assessments.Select(p=>new{p.Snapshot.Identity,p.Participation,p.ReasonCode,p.Explanation,p.Checks,Upstream=p.Upstream.Select(d=>d.DecisionId).ToArray(),ExclusionDecisionId=p.ExclusionProof?.DecisionId,p.NativeEntry}).ToArray(),Consumption=s.Evidence.Consumption.Select(c=>new{c.Strategy,c.Disposition,c.Key,c.ReceiptId,c.AvailableNs,c.OwnerTrigger}).ToArray()}}),
  EsDailyRuntimeCandidate c=>Value(new{c.CandidateToken,SelectionDecisionId=c.SelectionDecision.DecisionId,c.Values,c.Recipe}),
  EsDailyRuntimeRiskProposal r=>Value(new{CompositionDecisionId=r.Composition.DecisionId,r.Candidate.CandidateToken,r.Captured,r.ConfigurationHash,r.FundingRecipeId,r.FundingRecipeHash,r.RequiredAllocationCapital,r.Unit,r.Sizing,r.Funding,r.Environment,r.AccountAlias,r.Policy}),
  _=>throw new InvalidDataException("Unknown typed audit payload.")};
 static EsDailyField<EsDailyNumber> Ns(long n)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"nanoseconds","PhysicalClock",ExactText:n.ToString(CultureInfo.InvariantCulture)));
 static EsDailyAggregateDimensions Aggregate(ImmutableArray<EsDailyOperatorResult> decisions,EsDailyWaveHandoffOutcome? handoff){
  var terminal=decisions[^1];var state=terminal.ExecutionStatus!=EsDailyExecutionStatus.Evaluated?"StrategyError":terminal.BusinessDecision==EsDailyBusinessDecision.RiskApproved?handoff?.Phase switch{"Failed" or "Unknown"=>"StrategyError","Rejected"=>"NoTrade","Pending"=>"Pending","Accepted"=>"OrderSubmitted",_=>"RiskApproved"}:"NoTrade";
  return new(decisions[0].BusinessDecision==EsDailyBusinessDecision.NotApplicable?"NotApplicable":"Applicable",state,terminal.BusinessDecision is EsDailyBusinessDecision.InputUnavailable or EsDailyBusinessDecision.ConfigurationUnavailable?"Unavailable":"Ready","Complete","Unknown",handoff?.Phase??"NotObserved",terminal.Explanation,true,decisions.GroupBy(d=>d.ExecutionStatus).Select(g=>new EsDailyStageCount(g.Key,g.Count())).ToImmutableArray());
 }
 static readonly ConcurrentDictionary<Type,PropertyInfo[]> Properties=new();
 /// <summary>Direct typed conversion, without JSON, hashing or wire-validation traversal.</summary>
 public static EsDailyCanonicalValue Value(object? value)=>Project(value,0);
 static EsDailyCanonicalValue Project(object? value,int depth){
  if(depth>64)throw new InvalidDataException("Binary audit evidence depth limit exceeded.");
  if(value is null)return new EsDailyCanonicalValue.Null();if(value is EsDailyCanonicalValue canonical)return canonical;
  if(value is string s)return new EsDailyCanonicalValue.String(s);if(value is bool b)return new EsDailyCanonicalValue.Boolean(b);
  if(value is decimal d)return new EsDailyCanonicalValue.Decimal(d.ToString(CultureInfo.InvariantCulture));
  if(value is double f)return new EsDailyCanonicalValue.Float64(BitConverter.DoubleToUInt64Bits(f));if(value is float f32)return new EsDailyCanonicalValue.Float32(BitConverter.SingleToUInt32Bits(f32));
  if(value is sbyte or byte or short or ushort or int or uint or long or ulong)return new EsDailyCanonicalValue.Integer(Convert.ToString(value,CultureInfo.InvariantCulture)!);
  if(value is Guid guid)return new EsDailyCanonicalValue.String(guid.ToString("D"));if(value is Enum e)return new EsDailyCanonicalValue.String(e.ToString());
  if(value is DateOnly date)return new EsDailyCanonicalValue.String(date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture));if(value is DateTime utc)return new EsDailyCanonicalValue.String(utc.ToString("O",CultureInfo.InvariantCulture));if(value is DateTimeOffset offset)return new EsDailyCanonicalValue.String(offset.ToString("O",CultureInfo.InvariantCulture));
  if(value is IDictionary dictionary){var entries=ImmutableArray.CreateBuilder<KeyValuePair<string,EsDailyCanonicalValue>>();foreach(DictionaryEntry pair in dictionary){if(pair.Key is not string key)throw new InvalidDataException("String map keys required.");entries.Add(new(key,Project(pair.Value,depth+1)));}return new EsDailyCanonicalValue.Map(entries.ToImmutable());}
  if(value is IEnumerable sequence){var list=ImmutableArray.CreateBuilder<EsDailyCanonicalValue>();foreach(var item in sequence)list.Add(Project(item,depth+1));return new EsDailyCanonicalValue.List(list.ToImmutable());}
  var properties=Properties.GetOrAdd(value.GetType(),t=>t.GetProperties(BindingFlags.Public|BindingFlags.Instance).Where(p=>p.GetMethod is not null&&p.GetIndexParameters().Length==0).ToArray());
  return new EsDailyCanonicalValue.Map(properties.Select(p=>KeyValuePair.Create(p.Name,Project(p.GetValue(value),depth+1))).ToImmutableArray());
 }
}
