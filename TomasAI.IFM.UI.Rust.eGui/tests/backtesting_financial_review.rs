use ifm_ui_egui::backtesting::financial_review::{live_review,terminal_review,FinancialReview};
use serde_json::{json,Value};
fn output()->Value{json!({"run":{"runId":"current","generation":7},"effectiveInput":{"startDate":"2026-11-04","endDateInclusive":"2026-11-04"},"results":{"Financial":{"Reconciled":true,"LedgerCashUsd":50273,"GrossPnlUsd":275,"CommissionsUsd":2,"NetPnlUsd":273,"EstablishedTrades":1,"ClosedTrades":1,"OpenPositions":0}}})}
fn value<'a>(review:&'a FinancialReview,label:&str)->Option<&'a str>{review.metrics.iter().find(|v|v.label==label).unwrap().value.as_deref()}
#[test]fn final_summary_uses_exact_published_numbers_without_deriving_missing_statistics(){
    let original=output();let review=terminal_review(&original,"current",7).unwrap();
    for (label,expected) in [("Cash (USD)","50273"),("Gross realized P&L (USD)","275"),("Commissions / fees (USD)","2"),("Net realized P&L (USD)","273"),("Closed trades","1"),("Open positions","0")] {assert_eq!(value(&review,label),Some(expected));}
    for label in ["Winning trades","Losing trades","Net win rate (%)","Ledger maximum drawdown (USD)"]{assert_eq!(value(&review,label),None);}
    assert!(review.scope.ends_with("2026-11-04"));assert_eq!(original,output());
}
#[test]fn foreign_run_generation_and_absent_results_never_become_current_summary(){
    assert!(terminal_review(&output(),"other",7).is_none());assert!(terminal_review(&output(),"current",8).is_none());
    let mut input=output();input["results"]=Value::Null;assert!(terminal_review(&input,"current",7).is_none());
}
#[test]fn published_net_is_not_recomputed_and_failed_reconciliation_remains_visible(){
    let mut input=output();input["results"]["Financial"]["NetPnlUsd"]=json!(-99.25);input["results"]["Financial"]["Reconciled"]=json!(false);
    let review=terminal_review(&input,"current",7).unwrap();assert_eq!(value(&review,"Net realized P&L (USD)"),Some("-99.25"));assert!(review.status.contains("failed"));
}
#[test]fn multiday_totals_are_not_misrepresented_as_selected_day_results(){
    let mut input=output();input["effectiveInput"]["endDateInclusive"]=json!("2026-11-06");
    let review=terminal_review(&input,"current",7).unwrap();assert!(review.scope.contains("no per-day breakdown"));
}
#[test]fn live_drawdown_and_fees_come_only_from_actual_numeric_fields(){
    let input=json!({"cashUsd":50000,"grossPnlUsd":-100,"feesUsd":4.48,"netPnlUsd":-104.48,"maximumDrawdownUsd":120,"winningTrades":null,"closedTrades":"2"});
    let review=live_review(&input,"2026-11-04");assert_eq!(value(&review,"Ledger maximum drawdown (USD)"),Some("120"));assert_eq!(value(&review,"Commissions / fees (USD)"),Some("4.48"));assert_eq!(value(&review,"Closed trades"),None);assert!(review.scope.contains("cumulative"));
}
#[test]fn genuine_retained_financial_wire_shape_displays_without_inventing_absent_counts(){
    let page:Value=serde_json::from_str(include_str!("../../test-support/BacktestingUi/genuine-d866-retained-charts-page-002-v1.json")).unwrap();
    let finance=&page["financial"];assert!(finance.is_object());let review=live_review(finance,page["valueDate"].as_str().unwrap());
    assert!(value(&review,"Cash (USD)").is_some());assert!(value(&review,"Net realized P&L (USD)").is_some());assert_eq!(value(&review,"Closed trades"),None);
}
