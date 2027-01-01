using System.Text.RegularExpressions;
namespace TomasAI.IFM.Application.Storage.EsDailySnapshot;
/// <summary>Additive candidate DDL. No automatic purge or down migration is provided.</summary>
public static class EsDailySnapshotSchema
{
    public static string Name(string schema){if(!Regex.IsMatch(schema,"^[a-z][a-z0-9_]{0,62}$"))throw new ArgumentException("Unsafe projection schema.",nameof(schema));return schema;}
    public static string Create(string schema="trade")
    {
        schema=Name(schema);return $$"""
        CREATE SCHEMA IF NOT EXISTS {{schema}};
        CREATE TABLE IF NOT EXISTS {{schema}}.es_daily_strategy_signal_state(
          evaluation_id text PRIMARY KEY, namespace text NOT NULL, scope_id text NOT NULL, trigger_id uuid NOT NULL,
          strategy_code text NOT NULL, horizon text NOT NULL, snapshot_id text NOT NULL, snapshot_schema jsonb NOT NULL,
          snapshot_hash text NOT NULL, snapshot_canonical bytea NOT NULL, snapshot_data jsonb NOT NULL,
          original_trigger_hash text, publication_id text, contract text, value_date date, source_epoch text, source_ordinal bigint,
          session_revision bigint, exchange_event_ns bigint, original_created_ns bigint, received_ns bigint,captured_ns bigint,knowledge_cut_ns bigint,
          clock_domain text, origin_event uuid NOT NULL, origin_stream text NOT NULL, origin_revision bigint NOT NULL, initial_event uuid,
          operator_links jsonb NOT NULL DEFAULT '{}', applicability text, strategy_state text, input_readiness text,
          recording_state text NOT NULL DEFAULT 'Partial', group_id text,group_hash text, participation text,group_outcome text,selected boolean,
          financial_links jsonb NOT NULL DEFAULT '[]',finalized_data jsonb,
          UNIQUE(namespace,scope_id,trigger_id,strategy_code,horizon));
        CREATE TABLE IF NOT EXISTS {{schema}}.es_daily_strategy_operator_decision(
          evaluation_id text NOT NULL REFERENCES {{schema}}.es_daily_strategy_signal_state(evaluation_id),operator_ordinal integer NOT NULL CHECK(operator_ordinal BETWEEN 1 AND 5),
          decision_id text NOT NULL UNIQUE,operator_name text NOT NULL,evaluator_version text NOT NULL,result_schema jsonb NOT NULL,
          execution_status text NOT NULL,business_decision text,reason_code text NOT NULL,explanation text NOT NULL,checks jsonb NOT NULL,
          upstream_results jsonb NOT NULL,recording_identity text NOT NULL,started_ns bigint,finished_ns bigint,evaluated_ns bigint,clock_domain text,incident_category text,
          snapshot_hash text NOT NULL,content_hash text NOT NULL,result_canonical bytea NOT NULL,result_data jsonb NOT NULL,
          origin_event uuid NOT NULL,origin_stream text NOT NULL,origin_revision bigint NOT NULL,group_id text,group_hash text,group_evidence jsonb,
          PRIMARY KEY(evaluation_id,operator_ordinal));
        CREATE TABLE IF NOT EXISTS {{schema}}.es_daily_strategy_selection_group(
          group_id text PRIMARY KEY,grouping_version text NOT NULL,namespace text NOT NULL,scope_id text NOT NULL,trigger_id uuid NOT NULL,
          group_schema jsonb NOT NULL,content_hash text NOT NULL,group_canonical bytea NOT NULL,group_evidence jsonb NOT NULL,
          eligible jsonb NOT NULL,unknown_targets jsonb NOT NULL,proposed_winner text,final_selected jsonb NOT NULL,consumption jsonb NOT NULL,
          origin_event uuid NOT NULL,origin_stream text NOT NULL,origin_revision bigint NOT NULL,
          UNIQUE(grouping_version,namespace,scope_id,trigger_id));
        CREATE TABLE IF NOT EXISTS {{schema}}.es_daily_strategy_projection_source(
          stream text PRIMARY KEY,revision bigint NOT NULL,event_identity uuid NOT NULL,payload_hash text NOT NULL);
        CREATE TABLE IF NOT EXISTS {{schema}}.es_daily_strategy_projection_event(
          event_identity uuid PRIMARY KEY,stream text NOT NULL,revision bigint NOT NULL,payload_hash text NOT NULL,
          schema_name text NOT NULL,payload_utf8 bytea NOT NULL,projection_state text NOT NULL,diagnostic text,
          UNIQUE(stream,revision));
        CREATE INDEX IF NOT EXISTS es_daily_signal_trigger_idx ON {{schema}}.es_daily_strategy_signal_state(namespace,scope_id,trigger_id);
        CREATE INDEX IF NOT EXISTS es_daily_signal_session_idx ON {{schema}}.es_daily_strategy_signal_state(contract,value_date,exchange_event_ns,evaluation_id);
        CREATE INDEX IF NOT EXISTS es_daily_signal_group_idx ON {{schema}}.es_daily_strategy_signal_state(group_id);
        CREATE INDEX IF NOT EXISTS es_daily_operator_group_idx ON {{schema}}.es_daily_strategy_operator_decision(group_id,evaluation_id);
        """+Presentation.EsDailyPresentationProjectionSql.Create(schema)+Binary.EsDailyBinaryAuditSchema.Create;
    }
}
