use ifm_ui_egui::{services::broker_order_ui as ui, models::trade_contracts::*};
use serde_json::json;

#[test]
fn mutation_uses_separate_backend_decisions_without_inferencing_status_or_prices() {
    for (update, cancel) in [(true, false), (false, true), (true, true), (false, false)] {
        let order: BrokerOrderDefinition = serde_json::from_value(json!({
            "Id": {"ComponentId": "11111111-1111-1111-1111-111111111111"},
            "Order": {"Components": [{"ComponentId": "11111111-1111-1111-1111-111111111111"}]},
            "Status": "Cancelled", "CanUpdate": update, "CanCancel": cancel,
            "UpdateDisabledReason": "update reason", "CancelDisabledReason": "cancel reason"
        })).unwrap();
        let published = ui::mutation(&order, None, false).unwrap();
        assert_eq!(published.can_update, update);
        assert_eq!(published.can_cancel, cancel);
        assert_eq!(published.cancel_disabled_reason.as_deref(), Some("cancel reason"));
        let busy = ui::mutation(&order, None, true).unwrap();
        assert!(!busy.can_update && !busy.can_cancel);
        let missing = BrokerOrderDefinition { can_update: None, can_cancel: None, ..order };
        let published = ui::mutation(&missing, None, false).unwrap();
        assert!(!published.can_update && !published.can_cancel);
    }
}
