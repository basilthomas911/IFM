using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Presentation;
namespace TomasAI.IFM.Application.Storage.EsDailySnapshot.Presentation;
public sealed partial class EsDailyPresentationReader
{
 static readonly EsDailyCanonicalLimits detailLimits=new(128,1_048_576,100000);
 sealed record DetailParent(string Evaluation,string Hash,string SnapshotJson,string Recording,string? FinalizedJson);
 sealed record DetailOperator(int Ordinal,string Hash,string Json,byte[] Canonical);
 async Task<EsDailyPresentationEnvelope> Detail(IEnlistedPostgresTransaction tx,GetEsDailyPresentationQuery query,CancellationToken token)
 {
  var parents=await tx.QueryAsync($"SELECT evaluation_id,snapshot_hash,snapshot_data::text,recording_state,finalized_data::text,octet_length(snapshot_data::text),octet_length(finalized_data::text) FROM {prefix}.es_daily_strategy_signal_state WHERE namespace=$1 AND scope_id=$2 AND contract=$3 AND value_date=$4 AND trigger_id=$5 AND evaluation_id=$6 LIMIT 2",
   [query.Namespace,query.EvaluationScopeId,query.Contract,query.ValueDate,query.OriginalTriggerId,query.EvaluationId],r=>{
    if(r.GetInt32(5)>detailLimits.MaxBytes||!r.IsDBNull(6)&&r.GetInt32(6)>detailLimits.MaxBytes)throw new InvalidDataException("Snapshot detail source byte bound.");
    return new DetailParent(Required(r,0),Required(r,1),r.GetString(2),Required(r,3),r.IsDBNull(4)?null:r.GetString(4));
   },token,new(TimeSpan.FromMilliseconds(scope.TimeoutMilliseconds))).ConfigureAwait(false);
  if(parents.Count!=1)throw new InvalidOperationException("Exact snapshot evaluation was not observed in the requested source scope.");var parent=parents[0];
  var snapshot=EsDailySnapshotWire.Deserialize(Encoding.UTF8.GetBytes(parent.SnapshotJson),detailLimits);
  if(snapshot.Identity.EvaluationId!=query.EvaluationId||snapshot.Identity.OriginalTriggerId!=query.OriginalTriggerId||snapshot.Identity.Namespace!=query.Namespace||snapshot.Identity.EvaluationScopeId!=query.EvaluationScopeId||snapshot.SnapshotHash!=parent.Hash||snapshot.InstrumentSession.Value?.Contract.Value!=query.Contract||snapshot.InstrumentSession.Value?.ValueDate.Value!=query.ValueDate.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture))throw new InvalidDataException("Snapshot detail source identity conflict.");
  if(query.Kind==EsDailyPresentationKind.Snapshot)return EsDailyPresentationEncoding.Envelope(new EsDailyPresentationSnapshot(EsDailyPresentationContract.Version,"ReadonlySnapshot",snapshot.Identity.EvaluationId,snapshot.Identity.SnapshotId,parent.Hash,snapshot),"ReadonlySnapshot",EsDailyPresentationContract.MaximumDetailBytes);
  var raw=await tx.QueryAsync($"SELECT operator_ordinal,content_hash,result_data::text,result_canonical,octet_length(result_data::text),octet_length(result_canonical) FROM {prefix}.es_daily_strategy_operator_decision WHERE evaluation_id=$1 ORDER BY operator_ordinal LIMIT 6",[query.EvaluationId],r=>{
   if(r.GetInt32(4)>detailLimits.MaxBytes||r.GetInt32(5)>detailLimits.MaxBytes)throw new InvalidDataException("Operator detail byte bound.");return new DetailOperator(r.GetInt32(0),Required(r,1),r.GetString(2),r.GetFieldValue<byte[]>(3));
  },token,new(TimeSpan.FromMilliseconds(scope.TimeoutMilliseconds))).ConfigureAwait(false);
  if(raw.Count>5)throw new InvalidDataException("Operator detail count bound.");
  var actual=new SortedDictionary<int,(EsDailyOperatorResult Result,string Hash)>();
  foreach(var row in raw)
  {
   using var doc=JsonDocument.Parse(row.Json,new(){MaxDepth=128});var result=doc.RootElement.Deserialize<EsDailyOperatorResult>(EsDailyPresentationContract.Json())??throw new InvalidDataException("Operator detail absent.");
   var canonical=EsDailyCanonical.Encode(EsDailyCanonical.FromJson(doc.RootElement),detailLimits);
   if(row.Ordinal is <1 or >5||row.Ordinal!=(int)result.Operator||result.Identity!=snapshot.Identity||result.SnapshotHash!=snapshot.SnapshotHash||!canonical.AsSpan().SequenceEqual(row.Canonical)||Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(canonical))!=row.Hash||!EsDailyContractStructure.ValidateTerminalResult(result,detailLimits).IsEmpty||!actual.TryAdd(row.Ordinal,(result,row.Hash)))throw new InvalidDataException("Operator canonical/identity detail conflict.");
  }
  if(actual.Values.Select(v=>v.Result.DecisionId).Distinct().Count()!=actual.Count)throw new InvalidDataException("Duplicate operator decision identity.");
  var unresolved=new HashSet<int>();
  foreach(var (ordinal,value) in actual)
  {
   var priors=value.Result.PreviousResults;if(priors.Length!=ordinal-1||priors.Select(p=>p.DecisionId).Distinct().Count()!=priors.Length)throw new InvalidDataException("Exact prior operator roster required.");
   for(var i=1;i<ordinal;i++){var prior=priors[i-1];if(prior.Operator!=(EsDailyOperator)i)throw new InvalidDataException("Prior operator order conflict.");if(!actual.TryGetValue(i,out var earlier)){unresolved.Add(ordinal);continue;}if(prior.DecisionId!=earlier.Result.DecisionId||prior.ContentSha256!=earlier.Hash)throw new InvalidDataException("Prior canonical reference conflict.");}
  }
  var final=parent.FinalizedJson is null?null:JsonSerializer.Deserialize<EsDailyStrategyEvaluationFinalized>(parent.FinalizedJson,EsDailyPresentationContract.Json());
  if(final is not null)
  {
   if(!EsDailyProcessedDecisionSequence.SupportsFinalization(final.Schema)||final.Identity!=snapshot.Identity||final.SnapshotHash!=parent.Hash||!final.Aggregate.Finalized||final.TerminalResults.Length!=actual.Count||!EsDailyProcessedDecisionSequence.OrderedReferences(final.TerminalResults,final.Schema.Major==1)||!EsDailyProcessedDecisionSequence.Valid(actual.Values.Select(v=>v.Result).ToArray(),legacyFiveSlots:final.Schema.Major==1,workflowFailure:final.WorkflowFailure)||final.WorkflowFailure is not null&&final.Aggregate.StrategyState!="StrategyError"||final.Aggregate.RecordingState!=parent.Recording)throw new InvalidDataException("Finalization detail conflict.");
   for(var i=1;i<=actual.Count;i++){var reference=final.TerminalResults[i-1];var value=actual[i];if(reference.Operator!=(EsDailyOperator)i||reference.DecisionId!=value.Result.DecisionId||reference.ContentSha256!=value.Hash)throw new InvalidDataException("Finalization canonical reference conflict.");}
  }
  var stages=Enumerable.Range(1,5).Select(i=>actual.TryGetValue(i,out var value)?new EsDailyPresentationStage(i,((EsDailyOperator)i).ToString(),unresolved.Contains(i)?"ObservedPriorUnavailable":"Observed",value.Result.DecisionId,value.Hash,value.Result.ExecutionStatus.ToString(),value.Result.BusinessDecision?.ToString(),value.Result.ReasonCode,value.Result.Explanation,"Observed",value.Result.PreviousResults,
   value.Result.Checks.Select(c=>new EsDailyPresentationCheck(c.RuleCode,c.State,c.Explanation,JsonSerializer.Serialize(c.Actual,EsDailyPresentationContract.Json()),JsonSerializer.Serialize(c.Required,EsDailyPresentationContract.Json()),c.MissingFields,c.UpstreamDecisionId)).ToImmutableArray()):new EsDailyPresentationStage(i,((EsDailyOperator)i).ToString(),final is not null&&i>actual.Count?"NotRun":"NotObserved",null,null,null,null,null,null,"NotObserved",[],[])).ToImmutableArray();
  var cut=snapshot.ObservationCut.Value;var financial=final?.FinancialReceipts??[];
  var view=new EsDailyPresentationEvaluation(snapshot.Identity.EvaluationId,snapshot.Identity.SnapshotId,parent.Hash,snapshot.Identity.GroupId,snapshot.Identity.StrategyCode.ToString(),snapshot.Identity.OriginalTriggerId.ToString("D"),snapshot.Identity.Horizon,snapshot.InstrumentSession.Value?.Contract.Value,snapshot.InstrumentSession.Value?.ValueDate.Value,snapshot.Trigger.Value?.Mode.Value,snapshot.Trigger.Value?.Trend.Value,snapshot.Trigger.Value?.Price is{Status:EsDailyFieldStatus.Present,Value:{} price}?JsonSerializer.Serialize(price,EsDailyPresentationContract.Json()):null,
   EsDailyPresentationEncoding.Time(cut?.SignalCreatedNs.Status.ToString(),cut?.SignalCreatedNs.Value?.ExactText,cut?.SignalCreatedNs.Value?.NumericType.ToString(),cut?.SignalCreatedNs.Value?.Unit,cut?.ClockDomain.Value),stages,
   new(parent.Recording,final is null?"Partial":"Finalized",actual.Count==5,final is not null,"NotObserved","CanonicalReadModelVerified"){ProcessedDecisionPrefixComplete=final is not null,ProcessedOperatorCount=actual.Count,WorkflowFailure=final?.WorkflowFailure,WorkflowTerminalOutcome=final?.WorkflowFailure is not null?"StrategyError":null},new(financial.Length==0?"NotObserved":"RecordedReceipts",final?.Aggregate.FinancialEffect,final?.Aggregate.HandoffDisposition,financial.Length,"Observed",financial.Select(r=>JsonSerializer.Serialize(r,EsDailyPresentationContract.Json())).ToImmutableArray()),
   actual.TryGetValue(5,out var risk)&&risk.Result.ExecutionStatus==EsDailyExecutionStatus.Evaluated&&risk.Result.BusinessDecision==EsDailyBusinessDecision.RiskApproved);
  return EsDailyPresentationEncoding.Envelope(new EsDailyPresentationPage(EsDailyPresentationContract.Version,"EvaluationDetail",Cursor,false,null,[view],"ObservedCanonicalDetail"),"EvaluationDetail",EsDailyPresentationContract.MaximumDetailBytes);
 }
}
