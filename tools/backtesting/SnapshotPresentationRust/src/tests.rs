use super::*;
use sha2::{Digest,Sha256};
const FIXTURE:&[u8]=include_bytes!("../../../../.artifacts/sp17/csharp-wire-fixture-v2/page.json");
fn page()->Page {decode(FIXTURE).unwrap()}
fn bull()->Evaluation {page().evaluations.into_iter().find(|e|e.strategy==Strategy::MorningBull).unwrap()}
fn mutate(change:impl FnOnce(&mut serde_json::Value))->Vec<u8> {let mut v:serde_json::Value=serde_json::from_slice(FIXTURE).unwrap();change(&mut v);serde_json::to_vec(&v).unwrap()}

#[test]fn genuine_csharp_serialized_retained_readback_has_four_targets_twenty_explanations_and_opaque_ids() {
    assert_eq!(FIXTURE.len(),91661);assert_eq!(format!("{:x}",Sha256::digest(FIXTURE)),"16dbc9dd0ee601bccecb1a96647c8847064b86682ddd66d751c1b8402b1ad138");
    let page=page();assert_eq!(page.evaluations.len(),4);assert_eq!(page.evaluations.iter().map(|e|e.operators.len()).sum::<usize>(),20);
    for e in &page.evaluations {assert!(e.evaluation_id.starts_with("esdaily.eval.v1:"));for row in &e.operators {assert!(!row.explanation.as_ref().unwrap().is_empty());assert!(row.decision_id.is_some());}}
}
#[test]fn green_risk_is_never_rendered_as_a_submitted_trade() {let e=bull();assert!(e.risk_approved);assert!(e.financial.actual_receipt_json.is_empty());assert_eq!(e.financial.handoff_disposition.as_deref(),Some("NotObserved"));assert_eq!(end_state(&e),"Risk approved; submission not observed");}
#[test]fn only_an_explicit_recorded_handoff_disposition_reports_profile_suppression() {let mut e=bull();e.financial.handoff_disposition=Some("NotDispatchedByProfile".into());assert_eq!(end_state(&e),"Risk approved; not submitted by profile");}
#[test]fn negative_targets_keep_owning_operator_explanation() {
    for e in page().evaluations.into_iter().filter(|e|e.strategy!=Strategy::MorningBull) {let text=end_state(&e);assert!(text.starts_with("No Trade: Regime Discovery:"));assert!(text.contains(e.operators[0].explanation.as_deref().unwrap()));}
}
#[test]fn original_nanoseconds_beyond_f64_precision_roundtrip_exactly() {
    let mut e=bull();e.original_signal_time.exact_nanoseconds=Some("1793802780000000123".into());
    assert!(original_datetime(&e,chrono_tz::UTC).unwrap().contains(".000000123 UTC"));
    assert_eq!(e.original_signal_time.exact_nanoseconds.as_deref(),Some("1793802780000000123"));
}
#[test]fn missing_and_uninterpreted_time_stays_absent_without_assignment_or_exchange_fallback() {
    let mut e=bull();e.original_signal_time.status="NotCaptured".into();e.original_signal_time.encoding="Uninterpreted".into();e.original_signal_time.exact_nanoseconds=None;
    assert!(original_datetime(&e,chrono_tz::UTC).is_none());e.original_signal_time.status="Present".into();e.original_signal_time.exact_nanoseconds=Some("1793802780000000000".into());assert!(original_datetime(&e,chrono_tz::UTC).is_none());
}
#[test]fn negative_unix_ns_uses_floor_division_without_losing_fraction() {let mut e=bull();e.original_signal_time.exact_nanoseconds=Some("-1".into());assert_eq!(original_datetime(&e,chrono_tz::UTC).unwrap(),"1969-12-31 23:59:59.999999999 UTC");}
#[test]fn market_timezone_is_explicit_and_separate_from_stored_original_time() {let e=bull();let utc=original_datetime(&e,chrono_tz::UTC).unwrap();let et=original_datetime(&e,chrono_tz::America::New_York).unwrap();assert_ne!(utc,et);assert!(et.ends_with("EST"));}
#[test]fn numeric_json_timestamp_instead_of_exact_string_is_rejected() {let b=mutate(|v|v["evaluations"][0]["originalSignalTime"]["exactNanoseconds"]=serde_json::json!(1793802780000000000_i64));assert!(decode(&b).is_err());}
#[test]fn version_unknown_fields_and_legacy_guid_evaluation_identity_fail_closed() {
    let version=mutate(|v|v["schema"]="EsDailySnapshotPresentation.v9".into());assert!(decode(&version).is_err());
    let field=mutate(|v|v["legacyWorkflowId"]="invented".into());assert!(decode(&field).is_err());
    let guid=mutate(|v|v["evaluations"][0]["evaluationId"]="443fd628-b19b-42ae-b81b-6bff5d9009a0".into());assert!(decode(&guid).is_err());
}
#[test]fn duplicate_stage_and_canonical_prior_alias_are_rejected() {
    let stage=mutate(|v|{let duplicate=v["evaluations"][0]["operators"][0].clone();v["evaluations"][0]["operators"][1]=duplicate;});assert!(decode(&stage).is_err());
    let prior=mutate(|v|{let p=v["evaluations"][0]["operators"][4]["previousResults"][0].clone();v["evaluations"][0]["operators"][4]["previousResults"][1]=p;});assert!(decode(&prior).is_err());
}
#[test]fn absent_financial_observation_cannot_hide_a_receipt_or_claim_a_fill() {let b=mutate(|v|v["evaluations"][0]["financial"]["actualReceiptJson"]=serde_json::json!(["{\"kind\":\"Fill\"}"]));assert!(decode(&b).is_err());}
#[test]fn missing_operator_slot_cannot_be_silently_omitted() {let b=mutate(|v|{v["evaluations"][0]["operators"].as_array_mut().unwrap().pop();});assert!(decode(&b).is_err());}
#[test]fn stage_cannot_claim_another_operators_positive_or_pending_terminal() {
    let wrong=mutate(|v|v["evaluations"][0]["operators"][0]["businessDecision"]="RiskApproved".into());assert!(decode(&wrong).is_err());
    let pending=mutate(|v|v["evaluations"][0]["operators"][0]["executionStatus"]="Running".into());assert!(decode(&pending).is_err());
}
#[test]fn declared_recording_and_prior_availability_cannot_contradict_actual_roster() {
    let prior=mutate(|v|v["evaluations"][0]["operators"][1]["projectionState"]="ObservedPriorUnavailable".into());assert!(decode(&prior).is_err());
    let final_state=mutate(|v|v["evaluations"][0]["recording"]["finalizationObserved"]=false.into());assert!(decode(&final_state).is_err());
}
#[test]fn concise_grid_text_is_a_display_projection_without_erasing_stored_explanation() {let text="x".repeat(500);assert_eq!(short_text(&text,240).chars().count(),241);assert_eq!(text.len(),500);}
#[test]fn partial_recording_never_becomes_no_trade_or_submission() {let mut e=bull();e.recording.finalization_observed=false;e.recording.projection_state="Partial".into();assert_eq!(end_state(&e),"Recording incomplete");}
#[test]fn exact_technical_failure_survives_instead_of_green_success() {let mut e=bull();e.risk_approved=false;e.operators[0].execution_status=Some(Execution::TimedOut);e.operators[0].business_decision=Some(Decision::NoDecision);assert!(end_state(&e).starts_with("Technical outcome: Regime Discovery:"));}
#[test]fn headless_actual_egui_renderer_processes_all_four_targets_without_window_or_app_host() {
    let context=egui::Context::default();let page=page();let output=context.run(egui::RawInput::default(),|ctx|{
        egui::CentralPanel::default().show(ctx,|ui|{for e in &page.evaluations {assert!(render(ui,e,chrono_tz::America::New_York).is_none());render_details(ui,e);}});
    });assert!(!output.shapes.is_empty());
}
