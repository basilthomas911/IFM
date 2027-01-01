use ifm_ui_egui::backtesting::resident::Page;

#[test]
fn financial_completion_does_not_infer_audit_completion() {
    for phase in ["Pending", "Complete", "Failed"] {
        let page: Page = serde_json::from_value(serde_json::json!({
            "executionOutcome":"Completed", "complete":true,
            "financialView":{"positionState":"Flat","retired":true},
            "auditStatus":{"phase":phase,"committedEvents":252,"finalizedSnapshots":36}
        })).unwrap();
        assert_eq!(page.execution_outcome, "Completed");
        assert!(page.complete);
        assert_eq!(page.audit_status.as_ref().unwrap()["phase"],phase);
        assert_eq!(page.financial_view.as_ref().unwrap()["positionState"],"Flat");
    }
}
