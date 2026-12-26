namespace TomasAI.IFM.Application.Storage.EsDailySnapshot.Presentation;
/// <summary>Projection metadata only; backfill copies stored source fields without strategy execution.</summary>
public static class EsDailyPresentationProjectionSql
{
 public static string Create(string schema="trade")
 {
  var s=EsDailySnapshotSchema.Name(schema);return $$"""
  ALTER TABLE {{s}}.es_daily_strategy_signal_state ADD COLUMN IF NOT EXISTS signal_created_ns_text text;
  ALTER TABLE {{s}}.es_daily_strategy_signal_state ADD COLUMN IF NOT EXISTS signal_created_status text;
  ALTER TABLE {{s}}.es_daily_strategy_signal_state ADD COLUMN IF NOT EXISTS signal_created_unit text;
  ALTER TABLE {{s}}.es_daily_strategy_signal_state ADD COLUMN IF NOT EXISTS signal_created_numeric_type text;
  ALTER TABLE {{s}}.es_daily_strategy_signal_state ADD COLUMN IF NOT EXISTS signal_mode text;
  ALTER TABLE {{s}}.es_daily_strategy_signal_state ADD COLUMN IF NOT EXISTS signal_trend text;
  ALTER TABLE {{s}}.es_daily_strategy_signal_state ADD COLUMN IF NOT EXISTS signal_price_number jsonb;
  UPDATE {{s}}.es_daily_strategy_signal_state SET
    signal_created_ns_text=snapshot_data#>>'{observationCut,value,signalCreatedNs,value,exactText}',
    signal_created_status=coalesce(snapshot_data#>>'{observationCut,value,signalCreatedNs,status}','NotCaptured'),
    signal_created_unit=snapshot_data#>>'{observationCut,value,signalCreatedNs,value,unit}',
    signal_created_numeric_type=snapshot_data#>>'{observationCut,value,signalCreatedNs,value,numericType}',
    signal_mode=snapshot_data#>>'{trigger,value,mode,value}',signal_trend=snapshot_data#>>'{trigger,value,trend,value}',
    signal_price_number=CASE WHEN snapshot_data#>>'{trigger,value,price,status}'='Present' THEN snapshot_data#>'{trigger,value,price,value}' END
  WHERE signal_created_status IS NULL;
  ALTER TABLE {{s}}.es_daily_strategy_signal_state ADD COLUMN IF NOT EXISTS signal_created_sort_ns numeric GENERATED ALWAYS AS
    (CASE WHEN signal_created_status='Present' AND signal_created_numeric_type='Int64' AND signal_created_ns_text ~ '^-?[0-9]{1,19}$' THEN signal_created_ns_text::numeric END) STORED;
  CREATE INDEX IF NOT EXISTS es_daily_strategy_signal_presentation_idx ON {{s}}.es_daily_strategy_signal_state(namespace,scope_id,contract,value_date,signal_created_sort_ns DESC NULLS LAST,evaluation_id DESC);
  """;
 }
 public static string UpdateParent(string schema)
 {
  var s=EsDailySnapshotSchema.Name(schema);return $$"""
  UPDATE {{s}}.es_daily_strategy_signal_state SET
    signal_created_ns_text=snapshot_data#>>'{observationCut,value,signalCreatedNs,value,exactText}',
    signal_created_status=coalesce(snapshot_data#>>'{observationCut,value,signalCreatedNs,status}','NotCaptured'),
    signal_created_unit=snapshot_data#>>'{observationCut,value,signalCreatedNs,value,unit}',
    signal_created_numeric_type=snapshot_data#>>'{observationCut,value,signalCreatedNs,value,numericType}',
    signal_mode=snapshot_data#>>'{trigger,value,mode,value}',signal_trend=snapshot_data#>>'{trigger,value,trend,value}',
    signal_price_number=CASE WHEN snapshot_data#>>'{trigger,value,price,status}'='Present' THEN snapshot_data#>'{trigger,value,price,value}' END
  WHERE evaluation_id=$1 AND signal_created_status IS NULL
  """;
 }
}
