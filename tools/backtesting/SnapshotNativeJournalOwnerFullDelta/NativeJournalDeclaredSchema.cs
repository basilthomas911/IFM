namespace Ifm.SnapshotNativeJournalOwner;
public static partial class NativeJournalDeclaredSchema
{
 // Exact tables declared by owning EventSourceActorSchemaSql and SecuritiesSchemaSql.
 // Every nonempty row still requires independent source-only classification.
 public static bool ContainsTable(string name)=>name is
 "public.business_subscription_projection_issue" or
 "public.business_subscription_projection_receipt" or
 "public.command_log" or
 "public.event_aggregate_checkpoint" or
 "public.event_log" or
 "public.event_name_id" or
 "public.event_projector_outbox" or
 "public.event_projector_state" or
 "public.event_projector_stream_checkpoint" or
 "public.event_stream_id" or
 "public.futures_iti_epoch_bridge" or
 "public.futures_iti_epoch_seal" or
 "public.futures_iti_input_checkpoint" or
 "public.futures_iti_input_journal" or
 "public.futures_iti_journal_root" or
 "public.risk_history_projection_issue" or
 "public.risk_history_projection_progress" or
 "public.risk_history_projection_receipt" or
 "securities.futures_contract" or
 "securities.futures_contract_by_symbol" or
 "securities.futures_contract_rollover" or
 "securities.futures_option_contract" or
 "securities.futures_option_contract_by_symbol" or
 "securities.option_contract_expiry_calendar" or
 "securities.option_contract_expiry_calendar_state" or
 "securities.option_pricing_reference_bundle" or
 "securities.securities_reference_identity" or
 "securities.securities_reference_version";
}
