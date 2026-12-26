namespace Ifm.SnapshotPresentationStreamOwner;
public static class PresentationObservationSql
{
 // A WHERE predicate does not specify PostgreSQL expression-evaluation order.
 // MATERIALIZED makes the function's input relation contain sequences exclusively.
 public const string IdentityAndSequences="WITH owned_sequences AS MATERIALIZED (SELECT c.oid FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE c.relkind='S' AND n.nspname NOT LIKE 'pg_%' AND n.nspname<>'information_schema') SELECT current_user,current_database(),current_setting('default_transaction_read_only'),(pg_control_system()).system_identifier::text,(SELECT count(*) FROM owned_sequences),(SELECT count(*) FROM owned_sequences s WHERE has_sequence_privilege(@runtime,s.oid,'SELECT,USAGE,UPDATE'))";
}
