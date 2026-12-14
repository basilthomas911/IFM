use eframe::egui;
use ifm_ui_egui::backtesting::{
    ControlClient,
    results::{Detail, IndexPage, PositionPage},
};
use ifm_ui_egui::backtesting::{ControlStatus, RunReceipt, Workspace};

const INDEX: &str = include_str!("../../test-support/BacktestingResultsFixtures/index-v1.json");
const POSITIONS: &str =
    include_str!("../../test-support/BacktestingResultsFixtures/positions-v1.json");
const DETAIL: &str = include_str!("../../test-support/BacktestingResultsFixtures/detail-v1.json");

#[test]
fn original_full_wire_fixtures_preserve_the_exact_original_backend_contract_source() {
    use sha2::{Digest, Sha256};
    let provenance: serde_json::Value = serde_json::from_str(include_str!(
        "../../test-support/BacktestingResultsFixtures/provenance.json"
    ))
    .unwrap();
    let normalized_hash = |text: &str| {
        format!(
            "{:x}",
            Sha256::digest(
                text.trim_start_matches('\u{feff}')
                    .replace("\r\n", "\n")
                    .as_bytes()
            )
        )
    };
    let backend =
        include_str!("../../test-support/BacktestingResultsFixtures/contracts-source-v1.txt");
    assert_eq!(
        normalized_hash(backend),
        provenance["BackendContractNormalizedLfSha256"]
            .as_str()
            .unwrap()
    );
    for (name, text) in [
        ("index-v1.json", INDEX),
        ("positions-v1.json", POSITIONS),
        ("detail-v1.json", DETAIL),
    ] {
        assert_eq!(
            normalized_hash(text),
            provenance["FilesNormalizedLfSha256"][name]
                .as_str()
                .unwrap()
        );
    }
}

#[test]
fn complete_csharp_generated_wire_dtos_roundtrip_without_financial_recalculation() {
    let index: IndexPage = serde_json::from_str(INDEX).unwrap();
    let positions: PositionPage = serde_json::from_str(POSITIONS).unwrap();
    let detail: Detail = serde_json::from_str(DETAIL).unwrap();
    assert_eq!(
        index.scope.coverage["fixtureKind"],
        "SyntheticSerializationFixture_NotHistorical"
    );
    assert_eq!(index.metrics["netPnlUsd"].value.as_deref(), Some("48.00"));
    assert!(index.metrics["dailyMtmSharpe"].value.is_none());
    assert_eq!(
        index.metrics["dailyMtmSharpe"]
            .unavailable_reason
            .as_deref(),
        Some("InsufficientCompleteDailyEquity")
    );
    assert_eq!(positions.positions[0].status, "Closed");
    assert_eq!(positions.positions[0].open_quantity, 0);
    assert_eq!(positions.positions[1].status, "Open");
    assert_eq!(positions.positions[1].open_quantity, 1);
    assert_eq!(detail.fills[0].price, "6000.00");
    assert_eq!(detail.fills[1].signed_quantity, -1);
    assert_eq!(detail.fills[1].commission_usd, "1.00");
    assert_eq!(detail.cash_multiplier, "50");
    assert_eq!(index.scope, positions.scope);
    assert_eq!(positions.scope, detail.scope);
    for (original, decoded) in [
        (INDEX, serde_json::to_value(index).unwrap()),
        (POSITIONS, serde_json::to_value(positions).unwrap()),
        (DETAIL, serde_json::to_value(detail).unwrap()),
    ] {
        assert_eq!(
            serde_json::from_str::<serde_json::Value>(original).unwrap(),
            decoded
        );
    }
}

#[test]
fn actual_loopback_get_routes_deliver_full_dtos_with_run_generation_and_revision_fences() {
    use std::{
        io::{Read, Write},
        net::TcpListener,
        time::Duration,
    };
    let listener = TcpListener::bind("127.0.0.1:0").unwrap();
    let base = format!("http://{}", listener.local_addr().unwrap());
    let run = "11111111-1111-1111-1111-111111111111";
    let revision = "e".repeat(64);
    let routes = vec![
        format!("/api/backtesting/runs/{run}/results?parent=root&limit=128"),
        format!(
            "/api/backtesting/runs/{run}/results/positions?period=2026-11-04&state=all&limit=128&revision={revision}"
        ),
        format!(
            "/api/backtesting/runs/{run}/results/positions/Position%2FES%3A1001?period=2026-11-04&revision={revision}"
        ),
    ];
    let expected = routes.clone();
    let server = std::thread::spawn(move || {
        for (route, body) in expected.iter().zip([INDEX, POSITIONS, DETAIL]) {
            let (mut stream, _) = listener.accept().unwrap();
            stream
                .set_read_timeout(Some(Duration::from_secs(3)))
                .unwrap();
            let mut bytes = Vec::new();
            let mut buffer = [0u8; 1024];
            while !bytes.windows(4).any(|value| value == b"\r\n\r\n") {
                let count = stream.read(&mut buffer).unwrap();
                assert!(count > 0);
                bytes.extend_from_slice(&buffer[..count]);
                assert!(bytes.len() < 16384);
            }
            let headers = String::from_utf8(bytes).unwrap();
            assert!(headers.starts_with(&format!("GET {route} HTTP/1.1\r\n")));
            assert!(headers.contains(&format!("X-IFM-Backtesting-Run: {run}\r\n")));
            assert!(headers.contains("X-IFM-Backtesting-Generation: 1\r\n"));
            assert!(headers.contains(&format!("Authorization: Bearer {}\r\n", "a".repeat(64))));
            stream.write_all(format!("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {}\r\nConnection: close\r\n\r\n{body}",body.len()).as_bytes()).unwrap();
        }
    });
    let client = ControlClient::new(&base, "a".repeat(64))
        .unwrap()
        .for_retained(run, 1)
        .unwrap();
    let first: IndexPage =
        serde_json::from_value(client.request("GET", &routes[0], None).unwrap()).unwrap();
    let rows: PositionPage =
        serde_json::from_value(client.request("GET", &routes[1], None).unwrap()).unwrap();
    let detail: Detail =
        serde_json::from_value(client.request("GET", &routes[2], None).unwrap()).unwrap();
    assert_eq!(first.scope, rows.scope);
    assert_eq!(rows.scope, detail.scope);
    server.join().unwrap();
}

#[test]
fn results_tab_keeps_failed_run_status_distinct_from_financial_observations() {
    // An intentionally invalid run UUID makes the observer reject any attempted
    // read before opening a socket, even if the test process inherited settings.
    let run = RunReceipt {
        run_id: "invalid-offline-test-run".into(),
        generation: 1,
        stage: "Failed".into(),
        is_terminal: true,
        detail: "Required projection audit failed".into(),
        ..Default::default()
    };
    let mut state = Workspace {
        workspace_mode: ifm_ui_egui::backtesting::workspace_mode::BacktestMode::Application,
        results_tab: true,
        status: ControlStatus {
            mode: "Backtesting".into(),
            current_run: Some(run),
            ..Default::default()
        },
        ..Default::default()
    };
    let context = egui::Context::default();
    let output = context.run(
        egui::RawInput {
            screen_rect: Some(egui::Rect::from_min_size(
                egui::Pos2::ZERO,
                egui::vec2(1200.0, 900.0),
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
            egui::epaint::Shape::Text(text) => Some(text.galley.text().to_owned()),
            _ => None,
        })
        .collect();
    assert!(labels.iter().any(|label| label == "Run state: Failed"));
    assert!(
        labels
            .iter()
            .any(|label| label == "Required projection audit failed")
    );
    assert!(
        labels
            .iter()
            .any(|label| label.contains("overall run acceptance is separate"))
    );
    assert!(labels.iter().any(|label| label == "Output"));
}
