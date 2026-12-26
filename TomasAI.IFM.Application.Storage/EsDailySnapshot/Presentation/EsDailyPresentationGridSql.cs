namespace TomasAI.IFM.Application.Storage.EsDailySnapshot.Presentation;
public static class EsDailyPresentationGridSql
{
 public static string Select(string schema)
 {
  var s=EsDailySnapshotSchema.Name(schema);return $$"""
  WITH parent AS MATERIALIZED (
    SELECT evaluation_id,snapshot_id,snapshot_hash,group_id,strategy_code,trigger_id::text,horizon,contract,to_char(value_date,'YYYY-MM-DD') AS source_date,
      signal_mode,signal_trend,signal_price_number::text,
      signal_created_ns_text,signal_created_status,signal_created_unit,signal_created_numeric_type,clock_domain,
      recording_state,(finalized_data IS NOT NULL) AS finalized,
      finalized_data#>>'{aggregate,financialEffect}' AS financial_effect,
      finalized_data#>>'{aggregate,handoffDisposition}' AS handoff,
      jsonb_array_length(financial_links) AS financial_count,signal_created_sort_ns
    FROM {{s}}.es_daily_strategy_signal_state
    WHERE namespace=$1 AND scope_id=$2 AND contract=$3 AND value_date=$4
      AND ($5='' OR ($9::numeric IS NOT NULL AND (signal_created_sort_ns<$9::numeric OR signal_created_sort_ns IS NULL OR (signal_created_sort_ns=$9::numeric AND evaluation_id<$5)))
        OR ($9::numeric IS NULL AND signal_created_sort_ns IS NULL AND evaluation_id<$5))
      AND ($6::bigint IS NULL OR exchange_event_ns>=$6) AND ($7::bigint IS NULL OR exchange_event_ns<=$7)
    ORDER BY signal_created_sort_ns DESC NULLS LAST,evaluation_id DESC LIMIT $8
  )
  SELECT p.evaluation_id,p.snapshot_id,p.snapshot_hash,p.group_id,p.strategy_code,p.trigger_id,p.horizon,p.contract,p.source_date,
    p.signal_mode,p.signal_trend,p.signal_price_number,p.signal_created_ns_text,p.signal_created_status,p.signal_created_unit,p.signal_created_numeric_type,p.clock_domain,
    p.recording_state,p.finalized,p.financial_effect,p.handoff,p.financial_count,
    d.operator_ordinal,d.operator_name,d.decision_id,d.content_hash,d.execution_status,d.business_decision,d.reason_code,
    CASE WHEN octet_length(d.explanation)<=4096 THEN d.explanation ELSE left(d.explanation,1024)||' [Grid preview; open details for full explanation]' END
  FROM parent p LEFT JOIN {{s}}.es_daily_strategy_operator_decision d ON d.evaluation_id=p.evaluation_id
  ORDER BY p.signal_created_sort_ns DESC NULLS LAST,p.evaluation_id DESC,d.operator_ordinal LIMIT 105
  """;
 }
}
