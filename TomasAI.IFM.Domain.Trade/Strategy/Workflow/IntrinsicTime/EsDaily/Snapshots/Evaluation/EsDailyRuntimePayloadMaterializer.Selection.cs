using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
public sealed partial class EsDailyRuntimePayloadMaterializer
{
 static EsDailySelectionGroupEvidence Selection(EsDailyRuntimeSelectionGroup source,EsDailyRuntimeWireContext context)
 {
  var assessments=ImmutableArray.CreateBuilder<EsDailySelectionCandidateAssessment>(source.Assessments.Length);
  foreach(var p in source.Assessments){
   var snapshot=context.GetSnapshot(p.Snapshot);var checks=Checks(p.Checks,context);
   if(p.NativeEntry is{} native){var value=new EsDailySelectedNativeEntry(snapshot.SnapshotHash!,native.Ordinal,native.Price,native.EntryFraction,native.LogicalTarget,native.WaveDirection,native.OrderDirection);checks=checks.Add(new(EsDailySelectedNativeEntryCodec.CheckCode,"Performed","Exact native source entry selected provisionally by the strategy economic operator.",EsDailySelectedNativeEntryCodec.Write(value),new EsDailyCanonicalValue.String("ActualSameOrdinalNativeEntry"),[]));}
   var proof=p.ExclusionProof is{} decisive?EsDailyField<EsDailySourceReceipt>.Present(new(){EventId=T(decisive.DecisionId.ToString("D")),PayloadSha256=T(context.Reference(decisive).ContentSha256)}):new EsDailyField<EsDailySourceReceipt>();
   var candidate=new EsDailySelectionCandidateAssessment(new("SelectionCandidateAssessment"),snapshot.Identity.EvaluationId+":candidate","",snapshot.Identity,snapshot.SnapshotHash!,p.Participation,p.ReasonCode,p.Explanation,checks,p.Upstream.Select(context.Reference).ToImmutableArray(),proof,snapshot.PriorContext.Value??new());
   assessments.Add(candidate with{ContentHash=Hash(candidate,context.Limits)});
  }
  var sourceContext=SourceContext(source,context);var first=context.GetSnapshot(source.Assessments[0].Snapshot).Identity;
  var consumed=source.Consumption.Select(c=>new EsDailyConsumptionOutcome(c.Strategy,Opportunity(c.Key,context.Limits),c.Disposition,c.ReceiptId==Guid.Empty?new(){Status=EsDailyFieldStatus.NotAvailableAtCapture,Reason="Bounded volatile claim owner is full; existing claims are never evicted to reopen entries."}:EsDailyField<EsDailySourceReceipt>.Present(Receipt(c,source,context)))).ToImmutableArray();
  var evidence=new EsDailySelectionGroupEvidence{GroupId=first.GroupId,ContentHash="",Namespace=first.Namespace,EvaluationScopeId=first.EvaluationScopeId,OriginalTriggerId=first.OriginalTriggerId,Assessments=assessments.MoveToImmutable(),Eligible=source.Eligible,Unknown=source.Unknown,ProposedWinner=source.ProposedWinner,ConsumptionOutcomes=consumed,FinalSelected=source.Selected,OutcomeCode=source.OutcomeCode,DeadlineNs=N(source.DeadlineNs),SourceContext=EsDailyField<EsDailySourceReceipt>.Present(new(){SourceId=T("ProcessLocalSelectionGroup"),PayloadSha256=T(Hash(sourceContext,context.Limits))})};
  return evidence with{ContentHash=Hash(evidence,context.Limits)};
 }
 static ImmutableDictionary<string,string> SourceContext(EsDailyRuntimeSelectionGroup source,EsDailyRuntimeWireContext context)
 {
  var result=new Dictionary<string,string>(StringComparer.Ordinal);
  static string? Text<T>(EsDailyField<T>? f)where T:class=>f is{Status:EsDailyFieldStatus.Present,Value:not null}?JsonSerializer.Serialize(f.Value,EsDailySnapshotJson.CreateOptions()):null;
  foreach(var p in source.Assessments){var s=context.GetSnapshot(p.Snapshot);var values=new Dictionary<string,string?>{{"Namespace",s.Identity.Namespace},{"Scope",s.Identity.EvaluationScopeId},{"Trigger",s.Identity.OriginalTriggerId.ToString("D")},{"SourceEpoch",Text(s.ObservationCut.Value?.SourceEpoch)},{"SourceOrdinal",Text(s.ObservationCut.Value?.SourceOrdinal)},{"Signal",Text(s.ObservationCut.Value?.SignalCreatedNs)},{"Contract",Text(s.InstrumentSession.Value?.Contract)},{"Date",Text(s.InstrumentSession.Value?.ValueDate)}};foreach(var pair in values)if(pair.Value is not null)result.TryAdd(pair.Key,pair.Value);}
  return result.ToImmutableDictionary(StringComparer.Ordinal);
 }
}
