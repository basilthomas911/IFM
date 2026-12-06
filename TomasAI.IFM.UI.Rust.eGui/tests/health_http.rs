use ifm_ui_egui::{
    backend::health_http::HealthClient, state::operations_health::project as project_typed,
};
use serde_json::json;
use std::{
    io::{Read, Write},
    net::TcpListener,
    time::Duration,
};


/// Provides server for the health http implementation.
fn server(response: Vec<u8>, hold: Duration) -> (String, std::thread::JoinHandle<()>) {
    let listener = TcpListener::bind("127.0.0.1:0").unwrap();
    let endpoint = format!("http://{}/health", listener.local_addr().unwrap());
    let worker = std::thread::spawn(move || {
        let (mut stream, _) = listener.accept().unwrap();
        let mut request = [0; 4096];
        let _ = stream.read(&mut request);
        let _ = stream.write_all(&response);
        std::thread::sleep(hold);
    });
    (endpoint, worker)
}


/// Provides response for the health http implementation.
fn response(status: &str, body: &str) -> Vec<u8> {
    format!("HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {}\r\nConnection: close\r\n\r\n{body}",body.len()).into_bytes()
}


/// Failed readiness contains the actual diagnostic matrix; other HTTP reads keep their strict status contract.
#[tokio::test]
async fn structured_readiness_is_available_on_http_503() {
    let client = HealthClient::new().unwrap();
    let (url, worker) = server(response("503 Service Unavailable", r#"{"status":"Unhealthy"}"#), Duration::ZERO);
    let report = client.get_readiness_observation::<serde_json::Value>(&url, 1024,
        tokio::time::Instant::now() + Duration::from_secs(2)).await.unwrap();
    assert_eq!(report.value["status"], "Unhealthy");
    worker.join().unwrap();
}


/// Verifies that health transport enforces status size json and single deadline.
#[tokio::test]
async fn health_transport_enforces_status_size_json_and_single_deadline() {
    let client = HealthClient::new().unwrap();
    for (bytes,bound,expected) in [
        (response("200 OK","{\"revision\":42}"),1024,"success"),
        (response("503 Service Unavailable","{}"),1024,"HTTP 503"),
        (response("200 OK","not JSON"),1024,"invalid JSON"),
        (response("200 OK","{\"revision\":42}"),2,"bounded size"),
        (b"HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n10\r\n0123456789abcdef\r\n0\r\n\r\n".to_vec(),8,"bounded size"),
    ] {
        let(url,worker)=server(bytes,Duration::ZERO);let result=client.get(&url,bound,tokio::time::Instant::now()+Duration::from_secs(2)).await;
        if expected=="success"{assert_eq!(result.unwrap()["revision"],42);}else{assert!(result.err().unwrap().contains(expected));}
        worker.join().unwrap();
    }
    // Establish real HTTP and hold its incomplete body until the deadline fires.
    // Controlled Tokio time proves the deadline without assuming CPU scheduling
    // will resume this test within a 150 ms wall-clock window.
    let listener = TcpListener::bind("127.0.0.1:0").unwrap();
    let url = format!("http://{}/health", listener.local_addr().unwrap());
    let (headers_sent, headers_ready) = tokio::sync::oneshot::channel();
    let (release, held) = std::sync::mpsc::channel();
    let worker = std::thread::spawn(move || {
        let (mut stream, _) = listener.accept().unwrap();
        let mut request = [0; 4096];
        stream.read(&mut request).unwrap();
        stream.write_all(b"HTTP/1.1 200 OK\r\nContent-Length: 100\r\n\r\n").unwrap();
        headers_sent.send(()).unwrap();
        held.recv().unwrap();
    });
    let deadline = tokio::time::Instant::now() + Duration::from_secs(30);
    let pending = tokio::spawn(async move { client.get(&url, 1024, deadline).await });
    headers_ready.await.unwrap();
    tokio::time::pause();
    tokio::time::advance(Duration::from_secs(31)).await;
    let result = pending.await.unwrap();
    tokio::time::resume();
    release.send(()).unwrap();
    worker.join().unwrap();
    let error = result.err().unwrap();
    assert!(error.contains("deadline"));
}


/// Verifies that operations projection uses api time and reports bad or stale health as unknown.
#[test]
fn operations_projection_uses_api_time_and_reports_bad_or_stale_health_as_unknown() {
    let value = json!({"schemaVersion":1,"revision":42,"observedOnUtc":"2000-01-03T12:30:00Z","overallStatus":"Green","sessionState":"LiveTrading","valueDate":"2000-01-03","rejectedStaleGenerationPublications":0,
        "stages":[{"stage":"Options","status":"Green","reasonCode":"Healthy","reason":"Current","required":true,"pending":0,"capacity":32,"highWater":4,"received":20,"completed":20,"failed":0,"coalesced":5,"saturated":0,"marketDataAsOfUtc":"2000-01-03T12:29:59Z","p50Latency":"00:00:00.0010000","p95Latency":"00:00:00.0100000","p99Latency":"00:00:00.0200000"}],"datasets":[]});
    let now = chrono::DateTime::parse_from_rfc3339("2000-01-03T12:30:00Z")
        .unwrap()
        .to_utc();
    let result = project(&value, now).unwrap();
    assert_eq!(result.context["status"], "Green");
    assert!(result.context["summary"].contains("2000-01-03"));
    assert_eq!(result.rows[0].fields["SourceAge"], "1.0 s");
    assert_eq!(result.rows[0].fields["P50Latency"], "1.0 ms");
    assert!(
        project(&value, now + chrono::Duration::seconds(31))
            .err()
            .unwrap()
            .contains("stale")
    );
    assert!(
        project(&value, now - chrono::Duration::seconds(31))
            .err()
            .unwrap()
            .contains("clock")
    );
    let mut invalid = value;
    invalid["stages"][0]["status"] = "InventedGreen".into();
    assert!(project(&invalid, now).is_err());
}


/// Verifies that operational clock comes from api headers not market or workstation time.
#[tokio::test]
async fn operational_clock_comes_from_api_headers_not_market_or_workstation_time() {
    let body = r#"{"schemaVersion":1,"revision":1,"observedOnUtc":"2000-01-03T12:30:00Z","overallStatus":"Inactive","sessionState":"Closed","valueDate":null,"stages":[{"stage":"Actor routing/API","status":"Green","required":true,"reasonCode":"Healthy","reason":"Available while market closed"}],"datasets":[]}"#;
    let client = HealthClient::new().unwrap();
    for (header, expected) in [
        ("X-IFM-Server-Utc: 2000-01-03T12:30:00Z\r\n", "ok"),
        ("Date: Mon, 03 Jan 2000 12:30:00 GMT\r\n", "ok"),
        ("X-IFM-Server-Utc: 2000-01-03T12:31:00Z\r\n", "stale"),
        ("", "missing"),
        ("X-IFM-Server-Utc: invalid\r\n", "invalid"),
    ] {
        let raw = format!(
            "HTTP/1.1 200 OK\r\n{header}Content-Length: {}\r\nConnection: close\r\n\r\n{body}",
            body.len()
        );
        let (url, worker) = server(raw.into_bytes(), Duration::ZERO);
        let result = client
            .get_observation(
                &url,
                4096,
                tokio::time::Instant::now() + Duration::from_secs(2),
            )
            .await;
        if expected == "invalid" {
            assert!(result.err().unwrap().contains("clock header"));
        } else {
            let read = result.unwrap();
            if expected == "missing" {
                assert!(read.server_utc.is_none());
            } else {
                let projected = project(&read.value, read.server_utc.unwrap());
                if expected == "stale" {
                    assert!(projected.err().unwrap().contains("stale"));
                } else {
                    let projected = projected.unwrap();
                    assert_eq!(projected.context["status"], "Inactive");
                    assert_eq!(projected.rows.len(), 1);
                    assert_eq!(projected.rows[0].fields["Status"], "Green");
                }
            }
        }
        worker.join().unwrap();
    }
}


/// Provides project for the health http implementation.
fn project(
    value: &serde_json::Value,
    as_of: chrono::DateTime<chrono::Utc>,
) -> Result<ifm_ui_egui::contract_editor::ContractResult, String> {
    project_typed(
        &serde_json::from_value(value.clone()).map_err(|error| error.to_string())?,
        as_of,
    )
}

#[path = "support/operations_health_baseline.rs"]
mod baseline;

/// Native resources show real sampled counters and no managed-worker-only fields.
#[test]
fn native_counters_show_exact_values_without_legacy_fields() {
    let mut input = json!({"schemaVersion":1,"observedOnUtc":"2000-01-03T12:30:00Z","overallStatus":"Green","stages":[],
        "datasets":[{"resourceKind":"RustDataset","dataset":"Options/GLBX.MDP3","status":"Green","reason":"Healthy","processId":123,
        "lastObservedUtc":"2000-01-03T12:30:00Z","counters":{"Trade events":12345,"Publication queue capacity":256,"Publication queue pending":0,"IV solves":17},
        "ringUsed":0,"ringCapacity":0,"recordsStarted":0,"recordsCompleted":0,"cooperativeAttempts":0,"forcedTermination":false}]});
    let now = chrono::DateTime::parse_from_rfc3339("2000-01-03T12:30:00Z").unwrap().to_utc();
    let result = project(&input, now).unwrap();
    let fields = &result.rows[0].fields;
    assert_eq!(fields["Counter/Trade events"], "12345");
    assert_eq!(fields["Counter/Publication queue capacity"], "256");
    assert_eq!(fields["Counter/Publication queue pending"], "0");
    assert_eq!(fields["Counter/IV solves"], "17");
    for legacy in ["NativeConsumedProduced", "RingUsedCapacity", "ChannelUsedCapacity", "AggregationCompletedStarted", "CooperativeAttempts", "ProcessReplacements", "ReplacementLatched", "GracefulStopSucceeded", "ForcedTermination", "IncidentAge", "NextProbeUtc", "StartedOnUtc"] {
        assert!(!fields.contains_key(legacy), "Legacy field {legacy} remains");
    }
    input["datasets"][0]["counters"]["Trade events"] = (-1).into();
    assert!(project(&input, now).is_err());
}


/// Verifies that typed health preserves dataset counters and display fields.
#[test]
fn typed_health_preserves_dataset_counters_and_display_fields() {
    let input = json!({"schemaVersion":1,"revision":42,"observedOnUtc":"2000-01-03T12:30:00Z","overallStatus":"Yellow","sessionState":"LiveTrading","valueDate":"2000-01-03","rejectedStaleGenerationPublications":0,"stages":[],
      "datasets":[{"dataset":"GLBX.MDP3","status":"Yellow","reason":"Awaiting verification","processId":123,"generationId":"11112233-4455-6677-8899-aabbccddeeff","running":true,"healthy":false,
        "recordsConsumed":18446744073709551615u64,"recordsProduced":18446744073709551615u64,"ringUsed":0,"ringCapacity":128,
        "channelBatchCount":1,"channelBatchCapacity":4,"recordsStarted":10,"recordsCompleted":9,"processReplacementLatched":false,
        "lastHealthyUtc":"2000-01-03T12:29:59Z","incidentAge":"1.02:03:04.0050000"}]});
    let now = chrono::DateTime::parse_from_rfc3339("2000-01-03T12:30:00Z")
        .unwrap()
        .to_utc();
    let before = baseline::project(&input, now).unwrap();
    let typed = serde_json::from_slice::<
        ifm_ui_egui::models::operations_health::MarketDataOperationsHealthSnapshot,
    >(&serde_json::to_vec(&input).unwrap())
    .unwrap();
    let after = project_typed(&typed, now).unwrap();
    assert_eq!(before.context, after.context);
    assert_eq!(before.rows.len(), after.rows.len());
    for (a, b) in before.rows.iter().zip(&after.rows) {
        assert_eq!(a.id, b.id);
        assert_eq!(a.fields, b.fields);
    }
    assert_eq!(
        after.rows[0].fields["NativeConsumedProduced"],
        "18446744073709551615/18446744073709551615"
    );
}


/// Verifies that typed health transport preserves depth bounds without a json tree.
#[tokio::test]
async fn typed_health_transport_preserves_depth_bounds_without_a_json_tree() {
    use ifm_ui_egui::models::operations_health::MarketDataOperationsHealthSnapshot;
    let client = HealthClient::new().unwrap();
    for depth in [19, 20, 21] {
        let body = format!(
            "{{\"revision\":42,\"future\":{}0{}}}",
            "[".repeat(depth),
            "]".repeat(depth)
        );
        let (url, worker) = server(response("200 OK", &body), Duration::ZERO);
        let result = client
            .get_typed_observation::<MarketDataOperationsHealthSnapshot>(
                &url,
                4096,
                tokio::time::Instant::now() + Duration::from_secs(2),
            )
            .await;
        if depth == 19 {
            assert_eq!(result.unwrap().value.revision, Some(42));
        } else {
            assert!(result.err().unwrap().contains("nesting bound"));
        }
        worker.join().unwrap();
    }
}
