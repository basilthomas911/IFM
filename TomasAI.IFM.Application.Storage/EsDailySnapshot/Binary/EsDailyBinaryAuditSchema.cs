namespace TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
public static class EsDailyBinaryAuditSchema
{
 public const string Create="""
 CREATE SCHEMA IF NOT EXISTS strategy_audit_binary;
 CREATE TABLE IF NOT EXISTS strategy_audit_binary.shared_fact_v1(id uuid PRIMARY KEY,kind smallint NOT NULL,payload bytea NOT NULL);
 CREATE TABLE IF NOT EXISTS strategy_audit_binary.source_event_v1(
 event_id uuid PRIMARY KEY, namespace text NOT NULL,scope_id text NOT NULL,generation bigint NOT NULL,source_epoch uuid NOT NULL,
 group_id text NOT NULL,evaluation_id text NOT NULL,snapshot_id text NOT NULL,kind smallint NOT NULL,operator_ordinal smallint NOT NULL,payload bytea NOT NULL,
 UNIQUE(namespace,scope_id,generation,source_epoch,evaluation_id,kind,operator_ordinal));
 CREATE TABLE IF NOT EXISTS strategy_audit_binary.snapshot_v1(
 namespace text NOT NULL,scope_id text NOT NULL,generation bigint NOT NULL,source_epoch uuid NOT NULL,evaluation_id text NOT NULL,
 snapshot_id text NOT NULL,group_id text NOT NULL,runtime_snapshot_id uuid NOT NULL,strategy text NOT NULL,trigger_id uuid NOT NULL,contract text NOT NULL,
 generated_ns bigint,signal_created_ns bigint,source_ordinal bigint,trigger_payload bytea NOT NULL,milestone_kinds text[] NOT NULL,
 snapshot_event uuid NOT NULL REFERENCES strategy_audit_binary.source_event_v1(event_id),final_event uuid NOT NULL REFERENCES strategy_audit_binary.source_event_v1(event_id),
 PRIMARY KEY(namespace,scope_id,generation,source_epoch,evaluation_id),UNIQUE(namespace,scope_id,generation,source_epoch,runtime_snapshot_id));
 CREATE TABLE IF NOT EXISTS strategy_audit_binary.decision_v1(
 namespace text NOT NULL,scope_id text NOT NULL,generation bigint NOT NULL,source_epoch uuid NOT NULL,evaluation_id text NOT NULL,operator_ordinal smallint NOT NULL,
 decision_id text NOT NULL,operator_name text NOT NULL,execution_status text NOT NULL,business_decision text,reason_code text NOT NULL,explanation text NOT NULL,
 source_event uuid NOT NULL REFERENCES strategy_audit_binary.source_event_v1(event_id),
 PRIMARY KEY(namespace,scope_id,generation,source_epoch,evaluation_id,operator_ordinal));
 CREATE TABLE IF NOT EXISTS strategy_audit_binary.routing_v1(
 namespace text NOT NULL,scope_id text NOT NULL,generation bigint NOT NULL,source_epoch uuid NOT NULL,
 route_id uuid NOT NULL,trigger_id uuid NOT NULL,source_ordinal bigint,generated_ns bigint,contract text NOT NULL,
 source_event uuid NOT NULL REFERENCES strategy_audit_binary.source_event_v1(event_id),
 PRIMARY KEY(namespace,scope_id,generation,source_epoch,route_id));
 CREATE INDEX IF NOT EXISTS routing_v1_page_idx ON strategy_audit_binary.routing_v1(namespace,scope_id,generation,source_epoch,source_ordinal,trigger_id);
 CREATE INDEX IF NOT EXISTS snapshot_v1_page_idx ON strategy_audit_binary.snapshot_v1(namespace,scope_id,generation,source_epoch,source_ordinal,trigger_id,strategy);
 """;
}
