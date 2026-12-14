use egui_kittest::{Harness, kittest::Queryable};
use ifm_ui_egui::backtesting::{
    Command, ControlClient, ControlStatus, InputChoice, Publication, RunReceipt, StartInput,
    Workspace, decode_response,
};

fn receipt(id: &str, revision: i64) -> RunReceipt {
    RunReceipt {
        run_id: id.into(),
        generation: 1,
        revision,
        stage: "Replaying".into(),
        operation_id: "accepted-start".into(),
        ..Default::default()
    }
}
fn available() -> Workspace {
    Workspace {
        workspace_mode: ifm_ui_egui::backtesting::workspace_mode::BacktestMode::Application,
        status: ControlStatus {
            mode: "Backtesting".into(),
            bootstrap_ready: true,
            can_start: true,
            ..Default::default()
        },
        choices: vec![InputChoice {
            name: "Frozen ES Daily fixture".into(),
            source_manifest_sha256: "a".repeat(64),
            strategy_preset_sha256: "b".repeat(64),
            first_date: "2026-11-04".into(),
            last_date: "2026-11-04".into(),
            ..Default::default()
        }],
        start_date: "2026-11-04".into(),
        end_date: "2026-11-04".into(),
        initial_capital: "50000".into(),
        ..Default::default()
    }
}
#[test]
fn stale_status_and_uncorrelated_receipts_never_replace_the_current_run() {
    let mut state = Workspace::default();
    state.apply(Publication::Status(
        2,
        ControlStatus {
            current_run: Some(receipt("new", 3)),
            ..Default::default()
        },
    ));
    state.apply(Publication::Status(
        1,
        ControlStatus {
            current_run: Some(receipt("old", 20)),
            ..Default::default()
        },
    ));
    state.apply(Publication::Outcome(
        "unknown".into(),
        Ok(receipt("old", 30)),
    ));
    assert_eq!(state.status.current_run.as_ref().unwrap().run_id, "new");
    state.pending = Some("stop".into());
    state.apply(Publication::Outcome("stop".into(), Ok(receipt("old", 31))));
    assert_eq!(state.status.current_run.as_ref().unwrap().revision, 3);
}
#[test]
fn reconnection_resolves_the_accepted_start_without_a_new_operation() {
    let mut state = available();
    state.pending = Some("accepted-start".into());
    state.retry_start = Some(StartInput {
        operation_id: "accepted-start".into(),
        start_date: state.start_date.clone(),
        end_date_inclusive: state.end_date.clone(),
        initial_capital_usd: state.initial_capital.clone(),
        source_manifest_sha256: "a".repeat(64),
        strategy_preset_sha256: "b".repeat(64),
    });
    state.apply(Publication::Status(
        1,
        ControlStatus {
            current_run: Some(receipt("run", 2)),
            active_run: Some(receipt("run", 2)),
            ..Default::default()
        },
    ));
    assert!(state.pending.is_none());
    assert!(state.retry_start.is_none());
    assert!(state.active());
    state.apply(Publication::Error("Disconnected".into()));
    assert!(!state.status.can_start);
    assert!(!state.status.can_stop);
    assert!(state.active());
}
#[test]
fn ui_start_dispatches_once_and_locks_input_until_the_correlated_outcome() {
    let mut harness = Harness::new_state(
        |ctx, state: &mut (Workspace, Vec<Command>)| {
            eframe::egui::CentralPanel::default().show(ctx, |ui| {
                if let Some(command) = state.0.draw(ui) {
                    state.1.push(command);
                }
            });
        },
        (available(), Vec::new()),
    );
    harness.set_size(eframe::egui::vec2(1100., 800.));
    harness.run();
    harness.get_by_label("Start").click();
    harness.run();
    assert_eq!(harness.state().1.len(), 1);
    assert!(harness.state().0.pending.is_some());
    assert!(harness.state().0.active());
    harness.run();
    assert_eq!(harness.state().1.len(), 1);
    let Command::Start(input) = &harness.state().1[0] else {
        panic!("Expected Start intent")
    };
    assert_eq!(input.initial_capital_usd, "50000");
    assert_eq!(input.source_manifest_sha256, "a".repeat(64));
}
#[test]
fn ui_stop_uses_the_backend_run_generation_and_revision() {
    let mut state = available();
    state.status.can_start = false;
    state.status.can_stop = true;
    state.status.active_run = Some(receipt("active", 9));
    let mut harness = Harness::new_state(
        |ctx, state: &mut (Workspace, Vec<Command>)| {
            eframe::egui::CentralPanel::default().show(ctx, |ui| {
                if let Some(command) = state.0.draw(ui) {
                    state.1.push(command);
                }
            });
        },
        (state, Vec::new()),
    );
    harness.set_size(eframe::egui::vec2(1100., 800.));
    harness.run();
    harness.get_by_label("Stop").click();
    harness.run();
    let Command::Stop(stop) = &harness.state().1[0] else {
        panic!("Expected Stop intent")
    };
    assert_eq!(stop.run_id, "active");
    assert_eq!(stop.generation, 1);
    assert_eq!(stop.expected_revision, 9);
}
#[test]
fn control_transport_is_loopback_only_and_accepts_bounded_chunked_json() {
    assert!(ControlClient::new("http://example.com:22545", "a".repeat(64)).is_err());
    assert!(ControlClient::new("https://127.0.0.1:22545", "a".repeat(64)).is_err());
    assert!(ControlClient::new("http://127.0.0.1:22545", "TOKEN".into()).is_err());
    assert!(ControlClient::new("http://127.0.0.1:22545", "a".repeat(64)).is_ok());
    let json = decode_response(
        b"HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n7\r\n{\"a\":1}\r\n0\r\n\r\n",
    )
    .unwrap();
    assert_eq!(json["a"], 1);
    assert!(
        decode_response(b"HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\nff\r\nshort\r\n")
            .is_err()
    );
    assert!(decode_response(&vec![b'x'; 2 * 1024 * 1024 + 1]).is_err());
    assert_eq!(
        decode_response(
            b"HTTP/1.1 409 Conflict\r\nContent-Length: 20\r\n\r\n{\"reason\":\"fenced\"}"
        )
        .unwrap_err(),
        "HTTP 409: fenced"
    );
}
#[test]
fn decimal_capital_is_sent_as_a_number_and_nullable_qualified_reason_is_accepted() {
    let input = StartInput {
        operation_id: "op".into(),
        start_date: "2026-11-04".into(),
        end_date_inclusive: "2026-11-04".into(),
        initial_capital_usd: "50000.25".into(),
        source_manifest_sha256: "a".repeat(64),
        strategy_preset_sha256: "b".repeat(64),
    };
    let body = ifm_ui_egui::backtesting::start_body(&input).unwrap();
    assert!(body["initialCapitalUsd"].is_number());
    assert_eq!(body["initialCapitalUsd"].to_string(), "50000.25");
    assert!(
        ifm_ui_egui::backtesting::start_body(&StartInput {
            initial_capital_usd: "\"100\"".into(),
            ..input
        })
        .is_err()
    );
    let status: ControlStatus = serde_json::from_str(
        r#"{"mode":"Backtesting","bootstrapReady":true,"canStart":true,"unavailableReason":null}"#,
    )
    .unwrap();
    assert!(status.unavailable_reason.is_none());
}
#[test]
fn readonly_outputs_are_fenced_and_observer_failure_does_not_disable_stop() {
    let mut state = Workspace::default();
    state.apply(Publication::Status(
        1,
        ControlStatus {
            current_run: Some(receipt("run", 3)),
            can_stop: true,
            worker: Some(ifm_ui_egui::backtesting::WorkerEndpoint {
                run_id: "run".into(),
                generation: 1,
                base_url: "http://127.0.0.1:1".into(),
                capability_file: "unused-test-capability".into(),
            }),
            ..Default::default()
        },
    ));
    state.apply(Publication::Readonly(
        "run".into(),
        1,
        serde_json::json!({"runId":"foreign","generation":1}),
    ));
    assert!(state.readonly.is_none());
    state.apply(Publication::Readonly(
        "run".into(),
        1,
        serde_json::json!({"runId":"run","generation":1,"financial":{"netPnlUsd":12}}),
    ));
    assert!(state.readonly.is_some());
    state.apply(Publication::ProjectionError(ifm_ui_egui::backtesting::ProjectionFailure::read("run".into(),1,ifm_ui_egui::backtesting::ProjectionSource::LiveWorker,"Observer unavailable".into())));
    assert!(state.status.can_stop);
    state.apply(Publication::Status(
        2,
        ControlStatus {
            current_run: Some(receipt("next", 1)),
            ..Default::default()
        },
    ));
    assert!(state.readonly.is_none());
    assert!(state.result.is_none());
}
#[test]
fn real_loopback_observer_request_preserves_identity_and_cannot_submit_commands() {
    use std::io::{Read, Write};
    let listener = std::net::TcpListener::bind("127.0.0.1:0").unwrap();
    let address = listener.local_addr().unwrap();
    let run = uuid::Uuid::new_v4().to_string();
    let expected = run.clone();
    let token = std::env::temp_dir().join(format!(
        "ifm-backtesting-observer-{}.token",
        uuid::Uuid::new_v4()
    ));
    std::fs::write(&token, "a".repeat(64)).unwrap();
    let server = std::thread::spawn(move || {
        let (mut stream, _) = listener.accept().unwrap();
        stream
            .set_read_timeout(Some(std::time::Duration::from_secs(5)))
            .unwrap();
        let mut input = Vec::new();
        let mut byte = [0];
        while !input.ends_with(b"\r\n\r\n") {
            stream.read_exact(&mut byte).unwrap();
            input.push(byte[0]);
            assert!(input.len() < 4096);
        }
        let header = String::from_utf8(input).unwrap();
        assert!(header.starts_with("GET /api/backtesting/run/publications HTTP/1.1\r\n"));
        assert!(header.contains(&format!("X-IFM-Backtesting-Run: {expected}\r\n")));
        assert!(header.contains("X-IFM-Backtesting-Generation: 7\r\n"));
        assert!(header.contains("Authorization: Bearer "));
        let body = format!("{{\"runId\":\"{expected}\",\"generation\":7}}");
        write!(
            stream,
            "HTTP/1.1 200 OK\r\nContent-Length: {}\r\nConnection: close\r\n\r\n{body}",
            body.len()
        )
        .unwrap();
    });
    let endpoint = ifm_ui_egui::backtesting::WorkerEndpoint {
        run_id: run.clone(),
        generation: 7,
        base_url: format!("http://localhost:{}", address.port()),
        capability_file: token.to_string_lossy().into(),
    };
    let client = ControlClient::for_run(&endpoint).unwrap();
    assert!(
        client
            .request("POST", "/api/backtesting/start", None)
            .is_err()
    );
    let value = client
        .request("GET", "/api/backtesting/run/publications", None)
        .unwrap();
    assert_eq!(value["runId"], run);
    assert_eq!(value["generation"], 7);
    server.join().unwrap();
    std::fs::remove_file(token).unwrap();
}
#[test]
fn localhost_is_an_explicit_fixed_loopback_alias_not_a_general_dns_escape() {
    for value in [
        "http://localhost:22543",
        "http://localhost:22543/",
        "http://LOCALHOST:22543",
        "http://127.0.0.1:22543",
        "http://[::1]:22543",
    ] {
        assert!(ControlClient::new(value, "a".repeat(64)).is_ok(), "{value}");
    }
    for value in [
        "http://localhost",
        "http://localhost:",
        "http://localhost:0",
        "http://localhost:65536",
        "http://localhost:+80",
        "http://localhost:80//",
        "http://localhost:80/path",
        "http://localhost:80?x=1",
        "http://localhost:80#x",
        "http://user@localhost:80",
        "http://localhost.evil:80",
        "http://example.com:80",
        "http://0.0.0.0:80",
        "http://192.168.1.1:80",
        "http://[::]:80",
        "http://[2001:db8::1]:80",
        "http://127.0.0.1:0",
        "https://localhost:80",
    ] {
        assert!(
            ControlClient::new(value, "a".repeat(64)).is_err(),
            "{value}"
        );
    }
    assert!(ControlClient::new("http://localhost:22543", "INVALID".into()).is_err());
}
#[test]
fn rejected_input_unlocks_edits_but_an_uncertain_delivery_retains_the_same_start() {
    let mut state = available();
    let input = StartInput {
        operation_id: "start".into(),
        start_date: state.start_date.clone(),
        end_date_inclusive: state.end_date.clone(),
        initial_capital_usd: state.initial_capital.clone(),
        source_manifest_sha256: "a".repeat(64),
        strategy_preset_sha256: "b".repeat(64),
    };
    state.retry_start = Some(input.clone());
    state.pending = Some("start".into());
    state.apply(Publication::Outcome(
        "start".into(),
        Err("Uncertain delivery".into()),
    ));
    assert!(state.retry_start.is_some());
    assert!(state.active());
    state.pending = Some("start".into());
    state.apply(Publication::Outcome(
        "start".into(),
        Err("HTTP 422: BACKTEST.INPUT.LOCAL_DATE_COVERAGE_UNAVAILABLE".into()),
    ));
    assert!(state.retry_start.is_none());
    assert!(!state.active());
}
#[test]
fn an_accepted_start_is_reconciled_after_its_http_timeout_without_reissuing_it() {
    let mut state = available();
    state.retry_start = Some(StartInput {
        operation_id: "accepted-start".into(),
        start_date: state.start_date.clone(),
        end_date_inclusive: state.end_date.clone(),
        initial_capital_usd: state.initial_capital.clone(),
        source_manifest_sha256: "a".repeat(64),
        strategy_preset_sha256: "b".repeat(64),
    });
    state.pending = Some("accepted-start".into());
    state.apply(Publication::Outcome(
        "accepted-start".into(),
        Err("Request deadline expired".into()),
    ));
    assert!(state.pending.is_none());
    assert!(state.retry_start.is_some());
    state.apply(Publication::Status(
        1,
        ControlStatus {
            current_run: Some(receipt("run", 2)),
            active_run: Some(receipt("run", 2)),
            ..Default::default()
        },
    ));
    assert!(state.retry_start.is_none());
    assert!(state.error.is_empty());
}
#[test]
fn a_late_old_start_receipt_never_replaces_a_new_authoritative_run() {
    let mut state = available();
    state.status.current_run = Some(receipt("new", 5));
    state.start_predecessor = Some(("old".into(), 1));
    state.pending = Some("late".into());
    state.retry_start = Some(StartInput {
        operation_id: "late".into(),
        start_date: state.start_date.clone(),
        end_date_inclusive: state.end_date.clone(),
        initial_capital_usd: state.initial_capital.clone(),
        source_manifest_sha256: "a".repeat(64),
        strategy_preset_sha256: "b".repeat(64),
    });
    let mut old = receipt("old", 20);
    old.operation_id = "late".into();
    old.is_terminal = true;
    state.apply(Publication::Outcome("late".into(), Ok(old)));
    assert_eq!(state.status.current_run.as_ref().unwrap().run_id, "new");
    assert_eq!(state.status.current_run.as_ref().unwrap().revision, 5);
}
#[test]
fn explicit_stop_revision_rejection_releases_retry_and_recovered_status_clears_transport_error() {
    let mut state = available();
    state.status.can_stop = true;
    state.status.active_run = Some(receipt("run", 3));
    state.pending = Some("stop".into());
    state.retry_stop = Some(ifm_ui_egui::backtesting::StopInput {
        run_id: "run".into(),
        generation: 1,
        expected_revision: 2,
        operation_id: "stop".into(),
    });
    state.apply(Publication::Outcome(
        "stop".into(),
        Err("HTTP 409: BACKTEST.STOP.REVISION_CONFLICT".into()),
    ));
    assert!(state.retry_stop.is_none());
    state.apply(Publication::Error("Controller disconnected".into()));
    assert!(!state.status.can_stop);
    state.apply(Publication::Status(
        1,
        ControlStatus {
            current_run: Some(receipt("run", 3)),
            can_stop: true,
            ..Default::default()
        },
    ));
    assert!(state.error.is_empty());
    assert!(state.status.can_stop);
}
#[test]
fn backend_source_dates_initialize_the_calendar_without_defaulting_capital() {
    let mut state = Workspace::default();
    let source = available().choices;
    state.apply(Publication::Inputs(source));
    assert_eq!(state.start_date, "2026-11-04");
    assert_eq!(state.end_date, "2026-11-04");
    assert!(state.initial_capital.is_empty());
}
#[test]
fn a_removed_worker_discards_its_queued_old_publications_even_when_run_identity_is_unchanged() {
    let mut state = Workspace::default();
    let endpoint = ifm_ui_egui::backtesting::WorkerEndpoint {
        run_id: "run".into(),
        generation: 1,
        base_url: "http://127.0.0.1:1".into(),
        capability_file: "unused-test-capability".into(),
    };
    state.apply(Publication::Status(
        1,
        ControlStatus {
            current_run: Some(receipt("run", 3)),
            worker: Some(endpoint),
            ..Default::default()
        },
    ));
    state.apply(Publication::Readonly(
        "run".into(),
        1,
        serde_json::json!({"runId":"run","generation":1}),
    ));
    assert!(state.readonly.is_some());
    state.apply(Publication::Status(
        2,
        ControlStatus {
            current_run: Some(receipt("run", 4)),
            worker: None,
            ..Default::default()
        },
    ));
    assert!(state.readonly.is_none());
    state.apply(Publication::Readonly(
        "run".into(),
        1,
        serde_json::json!({"runId":"run","generation":1}),
    ));
    assert!(state.readonly.is_none());
}
fn page(run: &str, rows: Vec<serde_json::Value>, cursor: serde_json::Value) -> serde_json::Value {
    serde_json::json!({"runId":run,"generation":1,"snapshot":{"rows":rows,"signals":[]},"strategyPage":{"nextCursor":cursor}})
}
#[test]
fn demand_paging_preserves_original_rows_and_head_refreshes_do_not_regress_revisions() {
    use ifm_ui_egui::backtesting::observation::ObservationCache;
    let first = uuid::Uuid::new_v4().to_string();
    let second = uuid::Uuid::new_v4().to_string();
    let mut cache = ObservationCache::default();
    cache.bind("run", 1);
    let cursor = serde_json::json!({"beforeAtUtc":"2026-11-04T14:30:00Z","beforeSequence":20,"beforeWorkflowId":first});
    let head = page(
        "run",
        vec![serde_json::json!({"id":first,"revision":4})],
        cursor.clone(),
    );
    assert_eq!(
        cache.merge(head, false).unwrap()["snapshot"]["rows"]
            .as_array()
            .unwrap()
            .len(),
        1
    );
    let more = page(
        "run",
        vec![serde_json::json!({"id":second,"revision":2})],
        serde_json::Value::Null,
    );
    let value = cache.merge(more, true).unwrap();
    assert_eq!(value["snapshot"]["rows"].as_array().unwrap().len(), 2);
    assert_eq!(value["snapshot"]["pageNumber"], 2);
    assert_eq!(value["snapshot"]["hasMore"], false);
    let stale = page(
        "run",
        vec![serde_json::json!({"id":first,"revision":3})],
        cursor,
    );
    let value = cache.merge(stale, false).unwrap();
    assert_eq!(value["snapshot"]["rows"][0]["revision"], 4);
    assert_eq!(value["snapshot"]["rows"][1]["id"], second);
    assert!(cache.cursor.is_none());
}
#[test]
fn selected_workflow_details_require_the_current_run_uuid_and_grid_revision() {
    use ifm_ui_egui::backtesting::observation::ObservationCache;
    let id = uuid::Uuid::new_v4().to_string();
    let mut cache = ObservationCache::default();
    cache.bind("run", 1);
    assert!(cache.details(&id,4,serde_json::json!({"runId":"foreign","generation":1,"workflowId":id,"revision":4,"roots":[]})).is_err());
    assert!(cache.details(&id,4,serde_json::json!({"runId":"run","generation":1,"workflowId":id,"revision":3,"roots":[]})).is_err());
    cache.details(&id,4,serde_json::json!({"runId":"run","generation":1,"workflowId":id,"revision":4,"roots":[]})).unwrap();
    let value = cache
        .merge(page("run", vec![], serde_json::Value::Null), false)
        .unwrap();
    assert_eq!(value["snapshot"]["workflowId"], id);
    cache.bind("new", 1);
    assert!(cache.detail.is_none());
    assert!(
        cache
            .merge(page("run", vec![], serde_json::Value::Null), false)
            .is_err()
    );
}
#[test]
fn pagination_keeps_canonical_uuid_and_original_utc_precision() {
    use ifm_ui_egui::backtesting::observation::cursor_route;
    let id = uuid::Uuid::new_v4();
    let cursor = serde_json::json!({"beforeAtUtc":"2026-11-04T14:30:00.1234567Z","beforeSequence":20,"beforeWorkflowId":id.hyphenated().to_string()});
    let route = cursor_route(&cursor).unwrap();
    assert!(route.contains("14%3A30%3A00.1234567Z"));
    assert!(route.contains(&id.hyphenated().to_string()));
    let mut invalid = cursor;
    invalid["beforeWorkflowId"] = serde_json::Value::from(id.simple().to_string());
    assert!(cursor_route(&invalid).is_err());
}
#[test]
fn input_and_output_are_visible_together_in_the_existing_center_workspace() {
    use eframe::egui;
    let context = egui::Context::default();
    let mut state = available();
    let output = context.run(
        egui::RawInput {
            screen_rect: Some(egui::Rect::from_min_size(
                egui::Pos2::ZERO,
                egui::vec2(1000.0, 800.0),
            )),
            ..Default::default()
        },
        |ctx| {
            egui::CentralPanel::default().show(ctx, |ui| {
                assert!(state.draw(ui).is_none());
            });
        },
    );
    let labels: Vec<_> = output
        .shapes
        .iter()
        .filter_map(|shape| match &shape.shape {
            egui::epaint::Shape::Text(text) => Some((text.galley.text().to_owned(), text.pos.y)),
            _ => None,
        })
        .collect();
    let input = labels
        .iter()
        .find(|(label, _)| label == "Input")
        .expect("Input remains visible")
        .1;
    let result = labels
        .iter()
        .find(|(label, _)| label == "Output")
        .expect("Output remains visible")
        .1;
    assert!(
        result > input,
        "Output must be below Input in the same workspace"
    );
}
#[test]
fn isolated_shell_status_reports_controller_and_run_lifecycle_without_a_managed_bridge() {
    let mut state = Workspace {
        workspace_mode: ifm_ui_egui::backtesting::workspace_mode::BacktestMode::Application,
        ..Default::default()
    };
    assert_eq!(
        state.shell_status(),
        "Connecting to Backtesting controller..."
    );
    state.error = "Missing control token file".into();
    assert_eq!(
        state.shell_status(),
        "Backtesting configuration unavailable: Missing control token file"
    );
    state.error.clear();
    state.apply(Publication::Status(
        1,
        ControlStatus {
            mode: "Backtesting".into(),
            ..Default::default()
        },
    ));
    assert_eq!(
        state.shell_status(),
        "Backtesting bootstrap is preparing..."
    );
    state.apply(Publication::Status(
        2,
        ControlStatus {
            mode: "Backtesting".into(),
            bootstrap_ready: true,
            ..Default::default()
        },
    ));
    assert_eq!(state.shell_status(), "Backtesting ready — no run started");
    let mut reset = receipt("run", 3);
    reset.stage = "Reset".into();
    state.apply(Publication::Status(
        3,
        ControlStatus {
            mode: "Backtesting".into(),
            bootstrap_ready: true,
            current_run: Some(reset.clone()),
            ..Default::default()
        },
    ));
    assert_eq!(
        state.shell_status(),
        "Backtesting Reset — waiting for this run's worker"
    );
    reset.stage = "Stopped".into();
    reset.revision = 4;
    reset.is_terminal = true;
    state.apply(Publication::Status(
        4,
        ControlStatus {
            mode: "Backtesting".into(),
            bootstrap_ready: true,
            current_run: Some(reset),
            ..Default::default()
        },
    ));
    assert_eq!(state.shell_status(), "Backtesting Stopped");
    state.apply(Publication::Error("Connection closed".into()));
    assert_eq!(
        state.shell_status(),
        "Backtesting controller unavailable: Connection closed"
    );
    state.apply(Publication::Status(
        5,
        ControlStatus {
            mode: "Backtesting".into(),
            bootstrap_ready: true,
            ..Default::default()
        },
    ));
    assert!(!state.shell_status().contains("bridge"));
}
