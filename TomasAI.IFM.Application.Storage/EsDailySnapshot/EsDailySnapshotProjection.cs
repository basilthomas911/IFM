using System.Text;
using System.Text.Json;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
namespace TomasAI.IFM.Application.Storage.EsDailySnapshot;

/// <summary>Read-model writes only, using the existing event-source transaction owner.</summary>
public sealed class EsDailySnapshotProjection(string schema,EsDailyCanonicalLimits limits)
{
    readonly string prefix=EsDailySnapshotSchema.Name(schema);
    public async Task<bool> ApplyAsync(IEnlistedPostgresTransaction tx,EsDailyAuditEvent source,long revision,CancellationToken token=default)
    {
        if(revision<1||source.Id==Guid.Empty||string.IsNullOrEmpty(source.AggregateId))throw new InvalidDataException("Committed audit source identity/revision required.");
        using var payload=source.ReadPayload(limits);var json=payload.RootElement;
        await tx.ExecuteAsync("SELECT pg_advisory_xact_lock(hashtextextended($1,0))",[prefix+":"+source.AggregateId],token).ConfigureAwait(false);
        var existing=await tx.QueryAsync($"SELECT payload_hash,projection_state FROM {prefix}.es_daily_strategy_projection_event WHERE event_identity=$1",[source.Id],r=>(Hash:r.GetString(0),State:r.GetString(1)),token).ConfigureAwait(false);
        if(existing.Count>0){if(existing[0].Hash!=source.PayloadSha256)throw new InvalidDataException("Conflicting immutable audit event.");if(existing[0].State=="Projected")return true;}
        var checkpoint=await tx.ScalarAsync($"SELECT revision FROM {prefix}.es_daily_strategy_projection_source WHERE stream=$1",[source.AggregateId],token).ConfigureAwait(false);
        var previous=checkpoint is null?0:Convert.ToInt64(checkpoint,System.Globalization.CultureInfo.InvariantCulture);
        if(revision!=previous+1)throw new EsDailyProjectionGapException(source.AggregateId,previous+1,revision);
        await tx.ExecuteAsync($"INSERT INTO {prefix}.es_daily_strategy_projection_event(event_identity,stream,revision,payload_hash,schema_name,payload_utf8,projection_state) VALUES($1,$2,$3,$4,$5,$6,'Pending') ON CONFLICT(event_identity) DO NOTHING",[source.Id,source.AggregateId,revision,source.PayloadSha256,source.PayloadSchemaName,source.PayloadUtf8.ToArray()],token).ConfigureAwait(false);
        var version=json.GetProperty("schema");
        var major=version.GetProperty("major").GetInt32();
        var compact=source is EsDailyStrategyPipelineDecisionRecordedEvent&&major==2;
        var prefixFinal=source is EsDailyStrategyEvaluationFinalizedEvent&&major==2;
        if(version.GetProperty("name").GetString()!=source.PayloadSchemaName||source.PayloadSchemaName!=source.GetType().Name[..^5]||(!compact&&!prefixFinal&&major!=1)||version.GetProperty("minor").GetInt32()!=0||version.GetProperty("encodingVersion").GetString()!=EsDailyCanonical.Version)
        {
            await tx.ExecuteAsync($"UPDATE {prefix}.es_daily_strategy_projection_event SET projection_state='Incompatible',diagnostic='Unsupported schema; source checkpoint not advanced' WHERE event_identity=$1",[source.Id],token).ConfigureAwait(false);return false;
        }
        switch(source)
        {
            case EsDailyStrategySignalDecisionRecordedEvent:
                await Parent(tx,source,json.GetProperty("snapshot"),revision,true,token).ConfigureAwait(false);break;
            case EsDailyStrategyPipelineDecisionRecordedEvent:
                if(compact)
                {
                    if(json.TryGetProperty("snapshot",out _))throw new InvalidDataException("Compact decisions must reference their original snapshot.");
                    await RequireParent(tx,json.GetProperty("result"),token).ConfigureAwait(false);
                    await Operator(tx,source,json.GetProperty("result"),revision,token).ConfigureAwait(false);break;
                }
                if(json.GetProperty("snapshot").GetProperty("identity").GetProperty("evaluationId").GetString()!=json.GetProperty("result").GetProperty("identity").GetProperty("evaluationId").GetString()||json.GetProperty("snapshot").GetProperty("snapshotHash").GetString()!=json.GetProperty("result").GetProperty("snapshotHash").GetString())throw new InvalidDataException("Embedded operator/snapshot identity or hash conflict.");
                await Parent(tx,source,json.GetProperty("snapshot"),revision,false,token).ConfigureAwait(false);
                await Operator(tx,source,json.GetProperty("result"),revision,token).ConfigureAwait(false);break;
            case EsDailyStrategySelectionGroupResolvedEvent:
                await Group(tx,source,json.GetProperty("evidence"),revision,token).ConfigureAwait(false);break;
            case EsDailyStrategyEvaluationFinalizedEvent:
                await Finalize(tx,json,token).ConfigureAwait(false);break;
            case EsDailyStrategyEvaluationIncidentRecordedEvent:break;
            default:throw new NotSupportedException("Unsupported audit event wrapper.");
        }
        await tx.ExecuteAsync($"UPDATE {prefix}.es_daily_strategy_projection_event SET projection_state='Projected',diagnostic=NULL WHERE event_identity=$1",[source.Id],token).ConfigureAwait(false);
        await tx.ExecuteAsync($"INSERT INTO {prefix}.es_daily_strategy_projection_source(stream,revision,event_identity,payload_hash) VALUES($1,$2,$3,$4) ON CONFLICT(stream) DO UPDATE SET revision=EXCLUDED.revision,event_identity=EXCLUDED.event_identity,payload_hash=EXCLUDED.payload_hash",[source.AggregateId,revision,source.Id,source.PayloadSha256],token).ConfigureAwait(false);return true;
    }
    async Task RequireParent(IEnlistedPostgresTransaction tx,JsonElement raw,CancellationToken token)
    {
        var result=JsonSerializer.Deserialize<EsDailyOperatorResult>(raw,EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("Missing compact decision.");
        var id=result.Identity;
        var found=await tx.ScalarAsync($"SELECT 1 FROM {prefix}.es_daily_strategy_signal_state WHERE evaluation_id=$1 AND snapshot_hash=$2 AND snapshot_id=$3 AND group_id=$4 AND namespace=$5 AND scope_id=$6 AND trigger_id=$7 AND strategy_code=$8 AND horizon=$9",
            [id.EvaluationId,result.SnapshotHash,id.SnapshotId,id.GroupId,id.Namespace,id.EvaluationScopeId,id.OriginalTriggerId,id.StrategyCode.ToString(),id.Horizon],token).ConfigureAwait(false);
        if(found is null)throw new InvalidDataException("Compact decision has no matching immutable snapshot.");
    }
    async Task Parent(IEnlistedPostgresTransaction tx,EsDailyAuditEvent source,JsonElement raw,long revision,bool initial,CancellationToken token)
    {
        var snapshot=EsDailySnapshotWire.Deserialize(Encoding.UTF8.GetBytes(raw.GetRawText()),limits);var id=snapshot.Identity;
        if(snapshot.SnapshotHash is null)throw new InvalidDataException("Committed snapshot-bearing events require their original content hash.");
        var normalized=JsonSerializer.Serialize(snapshot,EsDailySnapshotJson.CreateOptions());var canonical=EsDailyCanonical.Encode(EsDailyCanonical.SnapshotValue(snapshot),limits);
        var stored=await tx.ScalarAsync($"""
        INSERT INTO {prefix}.es_daily_strategy_signal_state(evaluation_id,namespace,scope_id,trigger_id,strategy_code,horizon,snapshot_id,snapshot_schema,snapshot_hash,snapshot_canonical,snapshot_data,origin_event,origin_stream,origin_revision,initial_event,group_id)
        VALUES($1,$2,$3,$4,$5,$6,$7,$8::jsonb,$9,$10,$11::jsonb,$12,$13,$14,$15,$16)
        ON CONFLICT(evaluation_id) DO UPDATE SET initial_event=coalesce({prefix}.es_daily_strategy_signal_state.initial_event,EXCLUDED.initial_event)
        WHERE {prefix}.es_daily_strategy_signal_state.snapshot_hash=EXCLUDED.snapshot_hash AND {prefix}.es_daily_strategy_signal_state.snapshot_canonical=EXCLUDED.snapshot_canonical RETURNING 1
        """,[id.EvaluationId,id.Namespace,id.EvaluationScopeId,id.OriginalTriggerId,id.StrategyCode.ToString(),id.Horizon,id.SnapshotId,JsonSerializer.Serialize(id.Schema,EsDailySnapshotJson.CreateOptions()),snapshot.SnapshotHash,canonical,normalized,source.Id,source.AggregateId,revision,initial?source.Id:null,id.GroupId],token).ConfigureAwait(false);
        if(stored is null)throw new InvalidDataException("Immutable snapshot content conflict.");
        await tx.ExecuteAsync($"""
        UPDATE {prefix}.es_daily_strategy_signal_state SET
        original_trigger_hash=jsonb_extract_path_text(snapshot_data,'trigger','value','payloadSha256','value'),publication_id=jsonb_extract_path_text(snapshot_data,'trigger','value','publicationId','value'),
        contract=jsonb_extract_path_text(snapshot_data,'instrumentSession','value','contract','value'),value_date=(jsonb_extract_path_text(snapshot_data,'instrumentSession','value','valueDate','value'))::date,
        source_epoch=jsonb_extract_path_text(snapshot_data,'observationCut','value','sourceEpoch','value'),source_ordinal=(jsonb_extract_path_text(snapshot_data,'observationCut','value','sourceOrdinal','value','exactText'))::bigint,
        session_revision=(jsonb_extract_path_text(snapshot_data,'observationCut','value','sessionRevision','value','exactText'))::bigint,
        exchange_event_ns=(jsonb_extract_path_text(snapshot_data,'observationCut','value','exchangeEventNs','value','exactText'))::bigint,
        original_created_ns=(jsonb_extract_path_text(snapshot_data,'observationCut','value','originalCreatedOnNs','value','exactText'))::bigint,
        received_ns=(jsonb_extract_path_text(snapshot_data,'observationCut','value','receivedNs','value','exactText'))::bigint,captured_ns=(jsonb_extract_path_text(snapshot_data,'observationCut','value','capturedNs','value','exactText'))::bigint,
        knowledge_cut_ns=(jsonb_extract_path_text(snapshot_data,'observationCut','value','knowledgeCutNs','value','exactText'))::bigint,clock_domain=jsonb_extract_path_text(snapshot_data,'observationCut','value','clockDomain','value'),
        signal_created_ns_text=CASE WHEN signal_created_status IS NULL THEN jsonb_extract_path_text(snapshot_data,'observationCut','value','signalCreatedNs','value','exactText') ELSE signal_created_ns_text END,
        signal_created_unit=CASE WHEN signal_created_status IS NULL THEN jsonb_extract_path_text(snapshot_data,'observationCut','value','signalCreatedNs','value','unit') ELSE signal_created_unit END,
        signal_created_numeric_type=CASE WHEN signal_created_status IS NULL THEN jsonb_extract_path_text(snapshot_data,'observationCut','value','signalCreatedNs','value','numericType') ELSE signal_created_numeric_type END,
        signal_mode=CASE WHEN signal_created_status IS NULL THEN jsonb_extract_path_text(snapshot_data,'trigger','value','mode','value') ELSE signal_mode END,
        signal_trend=CASE WHEN signal_created_status IS NULL THEN jsonb_extract_path_text(snapshot_data,'trigger','value','trend','value') ELSE signal_trend END,
        signal_price_number=CASE WHEN signal_created_status IS NULL AND jsonb_extract_path_text(snapshot_data,'trigger','value','price','status')='Present' THEN jsonb_extract_path(snapshot_data,'trigger','value','price','value') ELSE signal_price_number END,
        signal_created_status=coalesce(signal_created_status,jsonb_extract_path_text(snapshot_data,'observationCut','value','signalCreatedNs','status'),'NotCaptured') WHERE evaluation_id=$1
        """,[id.EvaluationId],token).ConfigureAwait(false);
        await tx.ExecuteAsync($"UPDATE {prefix}.es_daily_strategy_signal_state s SET group_hash=g.content_hash,group_outcome=g.group_evidence->>'outcomeCode',selected=(g.final_selected ? s.strategy_code),participation=(SELECT a->>'participation' FROM jsonb_array_elements(g.group_evidence->'assessments') a WHERE a#>>'{{identity,strategyCode}}'=s.strategy_code LIMIT 1) FROM {prefix}.es_daily_strategy_selection_group g WHERE s.evaluation_id=$1 AND s.group_id=g.group_id",[id.EvaluationId],token).ConfigureAwait(false);
    }
    async Task Operator(IEnlistedPostgresTransaction tx,EsDailyAuditEvent source,JsonElement raw,long revision,CancellationToken token)
    {
        var result=JsonSerializer.Deserialize<EsDailyOperatorResult>(raw,EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("Missing result.");
        var errors=EsDailyContractStructure.ValidateTerminalResult(result,limits);if(!errors.IsEmpty)throw new InvalidDataException(string.Join(";",errors));
        if(result.BusinessDecision==EsDailyBusinessDecision.Selected&&(result.GroupEvidence is null||result.CandidateAssessment is null))throw new InvalidDataException("Selected result requires actual group and candidate evidence.");
        var canonical=EsDailyCanonical.Encode(EsDailyCanonical.FromJson(raw),limits);var hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(canonical));
        if(result.Operator==EsDailyOperator.TradeSelection&&result.GroupEvidence is not null)await Group(tx,source,raw.GetProperty("groupEvidence"),revision,token).ConfigureAwait(false);
        var inserted=await tx.ScalarAsync($"""
        INSERT INTO {prefix}.es_daily_strategy_operator_decision(evaluation_id,operator_ordinal,decision_id,operator_name,evaluator_version,result_schema,execution_status,business_decision,reason_code,explanation,checks,upstream_results,recording_identity,snapshot_hash,content_hash,result_canonical,result_data,origin_event,origin_stream,origin_revision,group_id,group_hash,group_evidence)
        VALUES($1,$2,$3,$4,$5,$6::jsonb,$7,$8,$9,$10,$11::jsonb,$12::jsonb,$13,$14,$15,$16,$17::jsonb,$18,$19,$20,$21,$22,$23::jsonb)
        ON CONFLICT(evaluation_id,operator_ordinal) DO UPDATE SET decision_id=EXCLUDED.decision_id
        WHERE {prefix}.es_daily_strategy_operator_decision.content_hash=EXCLUDED.content_hash AND {prefix}.es_daily_strategy_operator_decision.result_canonical=EXCLUDED.result_canonical RETURNING 1
        """,[result.Identity.EvaluationId,(int)result.Operator,result.DecisionId,result.Operator.ToString(),result.EvaluatorVersion,JsonSerializer.Serialize(result.Schema,EsDailySnapshotJson.CreateOptions()),result.ExecutionStatus.ToString(),result.BusinessDecision?.ToString(),result.ReasonCode,result.Explanation,JsonSerializer.Serialize(result.Checks,EsDailySnapshotJson.CreateOptions()),JsonSerializer.Serialize(result.PreviousResults,EsDailySnapshotJson.CreateOptions()),result.RecordingIdentity.ToString(),result.SnapshotHash,hash,canonical,raw.GetRawText(),source.Id,source.AggregateId,revision,result.GroupEvidence?.GroupId,result.GroupEvidence?.ContentHash,result.GroupEvidence is null?null:raw.GetProperty("groupEvidence").GetRawText()],token).ConfigureAwait(false);
        if(inserted is null)throw new InvalidDataException("Conflicting canonical operator result.");
        await tx.ExecuteAsync($"UPDATE {prefix}.es_daily_strategy_operator_decision SET started_ns=(result_data#>>'{{startedNs,value,exactText}}')::bigint,finished_ns=(result_data#>>'{{finishedNs,value,exactText}}')::bigint,evaluated_ns=(result_data#>>'{{evaluatedNs,value,exactText}}')::bigint,clock_domain=result_data->>'clockDomain',incident_category=result_data->>'incidentCategory' WHERE evaluation_id=$1 AND operator_ordinal=$2",[result.Identity.EvaluationId,(int)result.Operator],token).ConfigureAwait(false);
        await tx.ExecuteAsync($"UPDATE {prefix}.es_daily_strategy_signal_state SET operator_links=jsonb_set(operator_links,ARRAY[$2],$3::jsonb) WHERE evaluation_id=$1",[result.Identity.EvaluationId,((int)result.Operator).ToString(System.Globalization.CultureInfo.InvariantCulture),JsonSerializer.Serialize(new{result.DecisionId,result.ExecutionStatus,result.BusinessDecision},EsDailySnapshotJson.CreateOptions())],token).ConfigureAwait(false);
    }
    async Task Group(IEnlistedPostgresTransaction tx,EsDailyAuditEvent source,JsonElement raw,long revision,CancellationToken token)
    {
        var group=JsonSerializer.Deserialize<EsDailySelectionGroupEvidence>(raw,EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("Missing group.");
        if(!EsDailyContractStructure.IsSupported(group.Schema,"SelectionGroupEvidence")||group.GroupId!=EsDailyCanonicalIdentity.GroupId(group.Namespace,group.EvaluationScopeId,group.OriginalTriggerId,limits))throw new InvalidDataException("Group schema or technical identity conflict.");
        // The outer self-hash is omitted; all immutable peer/consumption evidence remains included.
        var entries=raw.EnumerateObject().Where(p=>p.Name!="contentHash").ToDictionary(p=>p.Name,p=>p.Value.Clone());
        var canonical=EsDailyCanonical.Encode(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(entries)),limits);
        var hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(canonical));if(hash!=group.ContentHash)throw new InvalidDataException("Group content hash conflict.");
        var inserted=await tx.ScalarAsync($"""
        INSERT INTO {prefix}.es_daily_strategy_selection_group(group_id,grouping_version,namespace,scope_id,trigger_id,group_schema,content_hash,group_canonical,group_evidence,eligible,unknown_targets,proposed_winner,final_selected,consumption,origin_event,origin_stream,origin_revision)
        VALUES($1,'EsDailySelectionGroup.v1',$2,$3,$4,$5::jsonb,$6,$7,$8::jsonb,$9::jsonb,$10::jsonb,$11,$12::jsonb,$13::jsonb,$14,$15,$16)
        ON CONFLICT(group_id) DO UPDATE SET content_hash=EXCLUDED.content_hash WHERE {prefix}.es_daily_strategy_selection_group.content_hash=EXCLUDED.content_hash AND {prefix}.es_daily_strategy_selection_group.group_canonical=EXCLUDED.group_canonical RETURNING 1
        """,[group.GroupId,group.Namespace,group.EvaluationScopeId,group.OriginalTriggerId,JsonSerializer.Serialize(group.Schema,EsDailySnapshotJson.CreateOptions()),group.ContentHash,canonical,raw.GetRawText(),JsonSerializer.Serialize(group.Eligible,EsDailySnapshotJson.CreateOptions()),JsonSerializer.Serialize(group.Unknown,EsDailySnapshotJson.CreateOptions()),group.ProposedWinner?.ToString(),JsonSerializer.Serialize(group.FinalSelected,EsDailySnapshotJson.CreateOptions()),JsonSerializer.Serialize(group.ConsumptionOutcomes,EsDailySnapshotJson.CreateOptions()),source.Id,source.AggregateId,revision],token).ConfigureAwait(false);
        if(inserted is null)throw new InvalidDataException("Immutable group conflict.");
        await tx.ExecuteAsync($"UPDATE {prefix}.es_daily_strategy_signal_state SET group_hash=$2,group_outcome=$3,selected=(strategy_code=ANY($4)) WHERE group_id=$1",[group.GroupId,group.ContentHash,group.OutcomeCode,group.FinalSelected.Select(s=>s.ToString()).ToArray()],token).ConfigureAwait(false);
        await tx.ExecuteAsync($"UPDATE {prefix}.es_daily_strategy_signal_state s SET participation=(SELECT a->>'participation' FROM jsonb_array_elements(g.group_evidence->'assessments') a WHERE a#>>'{{identity,strategyCode}}'=s.strategy_code LIMIT 1) FROM {prefix}.es_daily_strategy_selection_group g WHERE s.group_id=$1 AND g.group_id=s.group_id",[group.GroupId],token).ConfigureAwait(false);
    }
    async Task Finalize(IEnlistedPostgresTransaction tx,JsonElement raw,CancellationToken token)
    {
        var final=JsonSerializer.Deserialize<EsDailyStrategyEvaluationFinalized>(raw,EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("Missing final event.");
        var legacy=final.Schema.Major==1;
        if(!EsDailyProcessedDecisionSequence.SupportsFinalization(final.Schema)||!EsDailyProcessedDecisionSequence.OrderedReferences(final.TerminalResults,legacy)||!final.Aggregate.Finalized)throw new InvalidDataException("Finalization requires the ordered actual terminal prefix.");
        var stored=await tx.QueryAsync($"SELECT decision_id,content_hash,operator_ordinal,result_data::text FROM {prefix}.es_daily_strategy_operator_decision WHERE evaluation_id=$1 ORDER BY operator_ordinal",[final.Identity.EvaluationId],r=>(Id:r.GetString(0),Hash:r.GetString(1),Operator:r.GetInt32(2),Json:r.GetString(3)),token).ConfigureAwait(false);
        if(stored.Count!=final.TerminalResults.Length||final.TerminalResults.Any(reference=>!stored.Any(row=>row.Id==reference.DecisionId&&row.Hash==reference.ContentSha256&&row.Operator==(int)reference.Operator)))throw new InvalidDataException("Finalization references missing canonical results; projection remains incomplete.");
        if(!legacy)
        {
            var actual=stored.Select(r=>JsonSerializer.Deserialize<EsDailyOperatorResult>(r.Json,EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("Missing processed result.")).ToArray();
            if(!EsDailyProcessedDecisionSequence.Valid(actual,workflowFailure:final.WorkflowFailure)||actual.Any(r=>r.Identity!=final.Identity||r.SnapshotHash!=final.SnapshotHash)||final.WorkflowFailure is not null&&final.Aggregate.StrategyState!="StrategyError")throw new InvalidDataException("Finalization has a nonterminal, skipped or continued-after-terminal prefix.");
            for(var i=0;i<actual.Length;i++)foreach(var reference in actual[i].PreviousResults)if(reference.ContentSha256!=stored[(int)reference.Operator-1].Hash)throw new InvalidDataException("Processed prefix canonical upstream hash conflict.");
        }
        var changed=await tx.ExecuteAsync($"UPDATE {prefix}.es_daily_strategy_signal_state SET finalized_data=$2::jsonb,applicability=$3,strategy_state=$4,input_readiness=$5,recording_state=$6,financial_links=$7::jsonb WHERE evaluation_id=$1 AND snapshot_hash=$8 AND (finalized_data IS NULL OR finalized_data=$2::jsonb)",[final.Identity.EvaluationId,raw.GetRawText(),final.Aggregate.Applicability,final.Aggregate.StrategyState,final.Aggregate.InputReadiness,final.Aggregate.RecordingState,JsonSerializer.Serialize(final.FinancialReceipts,EsDailySnapshotJson.CreateOptions()),final.SnapshotHash],token).ConfigureAwait(false);
        if(changed!=1)throw new InvalidDataException("Finalization parent missing or conflicting.");
    }
}
public sealed class EsDailyProjectionGapException(string stream,long expected,long observed):InvalidOperationException($"Committed read-model gap in {stream}: expected {expected}, observed {observed}.")
{public string Stream{get;}=stream;public long Expected{get;}=expected;public long Observed{get;}=observed;}
