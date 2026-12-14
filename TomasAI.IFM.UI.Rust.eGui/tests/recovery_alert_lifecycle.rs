use ifm_ui_egui::{backend::{codec, schema::Registry}, services::notifications::Notifications, status_dialog::Severity,
    ui::errors::ErrorDialogs};

const FAILURE: &str = "Event.MarketDataFeedEvent.DatasetRecoveryFailed.2026-10-26";
const OUTCOME: &str = "Notify.MarketDataRecoveryOutcome.2026-10-26";
fn failure(id: u128, resetting: bool, role: &str) -> Vec<u8> {
    let mut value = codec::decode(include_bytes!("fixtures/backend/recovery-failure-event.wire.msgpack")).unwrap();
    let rmpv::Value::Array(fields) = &mut value else { panic!("Expected failure fields"); };
    fields[2] = uuid::Uuid::from_u128(id).to_string().into();
    fields[5] = uuid::Uuid::from_u128(42).to_string().into();
    fields[6] = "RustMarketDataOwner".into();
    fields[10] = format!("episode=1;revision=2;generation=3;replaced=0;resetting={resetting};root=Original failure;missing=[]").into();
    fields[17] = role.into();
    codec::raw(&value).unwrap()
}
fn outcome(id: u128, role: &str, ready: bool, at: &str) -> Vec<u8> {
    serde_json::to_vec(&serde_json::json!({"Version":1,"RecordId":uuid::Uuid::from_u128(id).to_string(),
        "OperationId":uuid::Uuid::from_u128(42).to_string(),"Role":role,"Dataset":"GLBX.MDP3","ValueDate":"2026-10-26",
        "OccurredAtUtc":at,"Severity":"success","MonitoringReady":ready,"Message":"Backend recovery outcome"})).unwrap()
}
#[test]
fn automatic_reset_warns_and_only_exhaustion_opens_an_error() {
    let registry = Registry::compiled().unwrap(); let mut n = Notifications::default();
    let warning = failure(1, true, "Options");
    assert!(n.event(&registry, FAILURE, &warning).unwrap());
    assert!(n.publication.error.is_empty()); assert!(n.publication.error_history.is_empty());
    assert_eq!(n.publication.outcome_dialogs[0].severity, Severity::Warning);
    assert!(!n.event(&registry, FAILURE, &warning).unwrap());
    assert!(n.event(&registry, FAILURE, &failure(2, false, "Options")).unwrap());
    assert!(n.publication.error.contains("Option Pipeline Recovery Failed"));
    assert_eq!(n.publication.error_history.len(), 1);
    assert_eq!(n.publication.status_rows.len(), 2);
}
#[test]
fn verified_recovery_closes_warning_and_error_but_preserves_history_and_deduplication() {
    let registry = Registry::compiled().unwrap(); let mut n = Notifications::default();
    let warning = failure(1, true, "Options"); let exhausted = failure(2, false, "Options");
    n.event(&registry, FAILURE, &warning).unwrap(); n.event(&registry, FAILURE, &exhausted).unwrap();
    let error = n.publication.error.clone(); let sequence = n.publication.error_sequence;
    let mut dialogs = ErrorDialogs::default(); dialogs.report(format!("sidebar:{sequence}"), error.clone());
    let unverified = outcome(3, "Options", false, "2026-10-26T13:00:00Z");
    n.event(&registry, OUTCOME, &unverified).unwrap();
    assert_eq!(n.publication.error, error); assert!(n.publication.resolved_alerts.is_empty());
    let verified = outcome(4, "Options", true, "2026-10-26T13:01:00Z");
    n.event(&registry, OUTCOME, &verified).unwrap();
    assert!(n.publication.error.is_empty()); assert!(n.publication.outcome_dialogs.is_empty());
    assert_eq!(n.publication.error_history, vec![(sequence, error.clone())]);
    assert_eq!(n.publication.status_rows.len(), 4);
    for resolved in &n.publication.resolved_alerts { dialogs.resolve(&format!("sidebar:{resolved}")); }
    assert_eq!(dialogs.message(), None);
    let mut coalesced = ErrorDialogs::default();
    for (sequence, message) in &n.publication.error_history { coalesced.report(format!("sidebar:{sequence}"), message.clone()); }
    for sequence in &n.publication.resolved_alerts { coalesced.resolve(&format!("sidebar:{sequence}")); }
    assert_eq!(coalesced.message(), None, "A delayed GUI receiving only the latest publication must not reopen historical alerts");
    dialogs.report(format!("sidebar:{sequence}"), error); assert_eq!(dialogs.message(), None);
    assert!(!n.event(&registry, OUTCOME, &verified).unwrap());
    assert!(!n.event(&registry, FAILURE, &warning).unwrap());
    // Even a previously unseen delayed notice cannot resurrect the resolved fault.
    assert!(!n.event(&registry, FAILURE, &failure(99, false, "Options")).unwrap());
    assert!(n.publication.error.is_empty());
}
#[test]
fn options_proof_cannot_clear_futures_or_unrelated_application_errors() {
    let registry = Registry::compiled().unwrap(); let mut n = Notifications::default();
    n.event(&registry, FAILURE, &failure(1, false, "Futures")).unwrap();
    let futures = n.publication.error.clone();
    n.event(&registry, OUTCOME, &outcome(2, "Options", true, "2026-10-26T13:01:00Z")).unwrap();
    assert_eq!(n.publication.error, futures); assert!(n.publication.resolved_alerts.is_empty());
    n.error("another-service".into(), "Unrelated application failure".into());
    let unrelated = n.publication.error_sequence;
    n.event(&registry, OUTCOME, &outcome(3, "Futures", true, "2026-10-26T13:01:00Z")).unwrap();
    assert_eq!(n.publication.error, "Unrelated application failure");
    assert!(!n.publication.resolved_alerts.contains(&unrelated));
}
#[test]
fn an_older_verified_result_cannot_clear_a_newer_failure() {
    let registry = Registry::compiled().unwrap(); let mut n = Notifications::default();
    n.event(&registry, FAILURE, &failure(1, false, "Options")).unwrap();
    let error = n.publication.error.clone();
    n.event(&registry, OUTCOME, &outcome(2, "Options", true, "2026-10-26T12:29:00Z")).unwrap();
    assert_eq!(n.publication.error, error); assert!(n.publication.resolved_alerts.is_empty());
    assert!(n.publication.outcome_dialogs.is_empty());
}

#[test]
fn error_text_cannot_masquerade_as_an_automatic_reset() {
    let registry = Registry::compiled().unwrap(); let mut n = Notifications::default();
    let mut wire = codec::decode(&failure(1, false, "Options")).unwrap();
    let rmpv::Value::Array(fields) = &mut wire else { panic!("Expected failure fields"); };
    fields[10] = "episode=1;resetting=false;root=provider text;resetting=true".into();
    n.event(&registry, FAILURE, &codec::raw(&wire).unwrap()).unwrap();
    assert!(!n.publication.error.is_empty());
    assert!(n.publication.outcome_dialogs.is_empty());
}

#[test]
fn resolving_one_dialog_preserves_other_errors_and_prevents_reopening() {
    let mut dialogs = ErrorDialogs::default();
    dialogs.report("sidebar:1".into(), "Options recovery exhausted".into());
    dialogs.report("placement".into(), "Unrelated placement failure".into());
    dialogs.resolve("sidebar:1");
    assert_eq!(dialogs.message(), Some("Unrelated placement failure"));
    dialogs.report("sidebar:1".into(), "Options recovery exhausted".into());
    dialogs.acknowledge(); assert_eq!(dialogs.message(), None);
}

#[test]
fn native_options_proof_does_not_resolve_an_api_recovery_failure() {
    let registry = Registry::compiled().unwrap(); let mut n = Notifications::default();
    let mut wire = codec::decode(&failure(1, false, "Options")).unwrap();
    let rmpv::Value::Array(fields) = &mut wire else { panic!("Expected failure fields"); };
    fields[6] = "ApiRecoveryUiNotifier".into();
    n.event(&registry, FAILURE, &codec::raw(&wire).unwrap()).unwrap();
    let error = n.publication.error.clone();
    assert!(error.contains("API Recovery Failed"));
    n.event(&registry, OUTCOME, &outcome(2, "Options", true, "2026-10-26T13:01:00Z")).unwrap();
    assert_eq!(n.publication.error, error); assert!(n.publication.resolved_alerts.is_empty());
}

#[tokio::test]
#[ignore = "Requires IFM_STANDALONE_TEST_NATS_URL pointing to an isolated test broker"]
async fn actual_nats_delivery_warns_escalates_and_resolves_without_deleting_history() {
    use ifm_ui_egui::backend::transport::{Backend, Settings};
    use std::{sync::Arc, time::Duration};
    let url = std::env::var("IFM_STANDALONE_TEST_NATS_URL").unwrap();
    let backend = Backend::connect(Settings { url: url.clone(), credentials_file: None, token: None,
        request_timeout: Duration::from_secs(5) }).await.unwrap();
    let raw = async_nats::connect(url).await.unwrap();
    let (send, mut receive) = tokio::sync::mpsc::channel(32);
    let (_actions, actions) = tokio::sync::mpsc::channel(32);
    let task = tokio::spawn(ifm_ui_egui::services::notifications::monitor(backend, Arc::new(Registry::compiled().unwrap()), send, actions));
    tokio::time::timeout(Duration::from_secs(5), receive.recv()).await.unwrap().unwrap();
    raw.publish(FAILURE, failure(801, true, "Options").into()).await.unwrap(); raw.flush().await.unwrap();
    let warning = tokio::time::timeout(Duration::from_secs(5), async {
        loop { let state = receive.recv().await.unwrap();
            if state.outcome_dialogs.iter().any(|n| n.severity == Severity::Warning) { break state; } }
    }).await.unwrap();
    assert!(!warning.error.contains("Option Pipeline Recovery Failed"));
    raw.publish(FAILURE, failure(802, false, "Options").into()).await.unwrap(); raw.flush().await.unwrap();
    let failed = tokio::time::timeout(Duration::from_secs(5), async {
        loop { let state = receive.recv().await.unwrap(); if state.error.contains("Option Pipeline Recovery Failed") { break state; } }
    }).await.unwrap();
    raw.publish(OUTCOME, outcome(803, "Options", false, "2026-10-26T13:00:00Z").into()).await.unwrap();
    raw.publish(OUTCOME, outcome(804, "Options", true, "2026-10-26T13:01:00Z").into()).await.unwrap(); raw.flush().await.unwrap();
    let resolved = tokio::time::timeout(Duration::from_secs(5), async {
        loop { let state = receive.recv().await.unwrap(); if state.resolved_alerts.contains(&failed.error_sequence) { break state; } }
    }).await.unwrap();
    assert!(resolved.error_history.iter().any(|(_, message)| message == &failed.error));
    assert!(resolved.status_rows.iter().any(|row| row.id == "outcome:00000000-0000-0000-0000-000000000324"));
    task.abort(); let _ = task.await;
}
